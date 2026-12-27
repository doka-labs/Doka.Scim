using System.Runtime.CompilerServices;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task GetAsyncResult_EarlierRequestRetriedWhileLaterRequestsKeepArriving_Completes201()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeArrivingLaterRequests(new StrongBox<int>(), cancellationToken);
        var first = await AcceptRecoveryUserAsync("original", "first", cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(first, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_EarlierRequestRetriedWhileLaterOnesArrive_CompletesBeforeTheArrivalsRunOut()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var arrivals = new StrongBox<int>();
        ArrangeArrivingLaterRequests(arrivals, cancellationToken);
        var first = await AcceptRecoveryUserAsync("original", "first", cancellationToken);

        // Act
        await ResultAsync(first, cancellationToken);

        // Assert
        Assert.InRange(Volatile.Read(ref arrivals.Value), 1, 63);
    }

    [Fact]
    public async Task GetAsyncResult_AfterMoreThanOneBatchOfUnavailableActors_Completes201()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await AcceptBehindUnavailableActorsAsync(cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(target, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_AfterMoreThanOneBatchOfUnavailableActors_LeavesTheirRequestsPending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await AcceptBehindUnavailableActorsAsync(cancellationToken);

        // Act
        await ResultAsync(target, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var pending = await store.ReadPendingWindowAsync(34, ScimAsyncStates.Any, null, null, cancellationToken);
        Assert.Equal(33, pending.Count);
    }

    [Fact]
    public async Task GetAsyncResult_OtherRequestWhileAnAuthorityRestoreTimesOut_Completes201()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var restore = await ArrangeTimedOutRestoreAsync(cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(restore.Other, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_RequestWhoseAuthorityRestoreTimedOut_StaysPending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var restore = await ArrangeTimedOutRestoreAsync(cancellationToken);
        await ResultAsync(restore.Other, cancellationToken);

        // Act
        using var pending = await SendAsync(
            HttpMethod.Get,
            restore.Blocked,
            new AsyncSend { Actor = "blocked" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
    }

    [Fact]
    public async Task GetAsyncResult_RequestWhoseAuthorityRestoreTimedOutOnceTheAuthorityAnswers_Completes201()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var restore = await ArrangeTimedOutRestoreAsync(cancellationToken);
        await ResultAsync(restore.Other, cancellationToken);
        using var pending = await SendAsync(
            HttpMethod.Get,
            restore.Blocked,
            new AsyncSend { Actor = "blocked" },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        restore.Release();

        // Act
        var token = await ResultAsync(restore.Blocked, "blocked", cancellationToken);

        // Assert
        var recovered = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "201",
            recovered
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    private static string RecoveryUser(
        string name
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
            userName = name,
        });

    /// <summary>
    /// Restores the original actor only on its second attempt; until then every restore attempt posts another deferred
    /// request from a later actor, up to 64 of them, and counts it.
    /// </summary>
    private void ArrangeArrivingLaterRequests(
        StrongBox<int> arrivals,
        CancellationToken cancellationToken
    )
    {
        var attempts = new StrongBox<int>();
        _authority.Restore = async (owner, _) =>
        {
            if (owner.ActorId == "original")
            {
                if (Interlocked.Increment(ref attempts.Value) > 1)
                {
                    return Authority.Principal(owner.ActorId);
                }
            }
            else if (Volatile.Read(ref attempts.Value) > 1)
            {
                return null;
            }

            var index = Interlocked.Increment(ref arrivals.Value);
            if (index <= 64)
            {
                using var later = await SendAsync(
                    HttpMethod.Post,
                    "Users",
                    new AsyncSend(RecoveryUser(FormattableString.Invariant($"later-{index}")))
                    {
                        Async = true,
                        Actor = "later",
                    },
                    cancellationToken);
            }

            return null;
        };
    }

    private async Task<string> AcceptBehindUnavailableActorsAsync(
        CancellationToken cancellationToken
    )
    {
        for (var index = 0; index < 33; index++)
        {
            await AcceptRecoveryUserAsync(
                "unavailable",
                FormattableString.Invariant($"pending-{index}"),
                cancellationToken);
        }

        var target = await AcceptRecoveryUserAsync("original", "after-the-prefix", cancellationToken);
        _authority.Restore = (scope, _) => Task.FromResult(
            scope.ActorId == "original"
                ? Authority.Principal(scope.ActorId)
                : null);

        return target;
    }

    /// <summary>
    /// Restarts with a write budget that only a jump of the clock exhausts, blocks the restore of the "blocked" actor
    /// until released, and jumps once another request was accepted, so that the budget cancels that restore.
    /// </summary>
    private async Task<TimedOutRestore> ArrangeTimedOutRestoreAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The asynchronous worker polls with this clock, so it has to run beside the jump.
        var clock = new ScimJumpClock(runs: true);
        var budget = TimeSpan.FromDays(1);
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder => builder.Services.AddSingleton(
                    new ScimOperationBudgetOptions
                    {
                        Read = budget,
                        Write = budget,
                    }),
            },
            cancellationToken);

        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restore = new TimedOutRestore();
        _authority.Restore = async (owner, callbackCancellationToken) =>
        {
            if (owner.ActorId == "blocked"
                && !restore.Released)
            {
                // WHY: The clock jumps once. The worker may start again with this request before it reaches the other
                // one, and a second wait would then never end.
                if (cancelled.Task.IsCompleted)
                {
                    throw new TimeoutException("The authority still does not answer.");
                }

                try
                {
                    blocked.TrySetResult();
                    await restore.WaitAsync(callbackCancellationToken);
                }
                catch (OperationCanceledException) when (callbackCancellationToken.IsCancellationRequested)
                {
                    cancelled.TrySetResult();
                    throw;
                }
            }

            return Authority.Principal(owner.ActorId);
        };

        restore.Blocked = await AcceptRecoveryUserAsync("blocked", "blocked", cancellationToken);
        restore.Other = await AcceptRecoveryUserAsync("original", "other", cancellationToken);
        await blocked.Task.WaitAsync(cancellationToken);
        clock.Jump(budget);
        await cancelled.Task.WaitAsync(cancellationToken);

        return restore;
    }

    private async Task<string> AcceptRecoveryUserAsync(
        string actor,
        string name,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(RecoveryUser(name))
            {
                Async = true,
                Actor = actor,
            },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        return "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single();
    }

    /// <summary>
    /// Release gate of a blocked authority restore; disposing it releases the restore so the host can stop.
    /// </summary>
    private sealed class TimedOutRestore : IDisposable
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal string Blocked { get; set; } = string.Empty;

        internal string Other { get; set; } = string.Empty;

        internal bool Released => _release.Task.IsCompleted;

        public void Dispose() => Release();

        internal Task WaitAsync(
            CancellationToken cancellationToken
        ) => _release.Task.WaitAsync(cancellationToken);

        internal void Release() => _release.TrySetResult();
    }
}
