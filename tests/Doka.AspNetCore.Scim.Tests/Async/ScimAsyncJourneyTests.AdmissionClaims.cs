using System.Runtime.CompilerServices;
using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly ScimProvisioningScope s_original = new("tenant", "source", "original");

    [Fact]
    public async Task Worker_CallerCannotBeRestored_NeverClaimsTheWorkOrIssuesAClaimStatement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(1, cancellationToken);
        var restorations = new StrongBox<int>();
        _authority.Restore = (_, _) =>
        {
            Interlocked.Increment(ref restorations.Value);

            return Task.FromResult<ClaimsPrincipal?>(null);
        };

        // Act
        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);
        await observer
            .ScansAsync(3)
            .WaitAsync(cancellationToken);

        await using var blocking = await HoldPermitAsync(cancellationToken);
        var observed = await ObserveAsync(txn, cancellationToken);

        // Assert
        Assert.True(Volatile.Read(ref restorations.Value) >= 2);
        Assert.Equal(0, observer.Claims);
        Assert.Equal(0, observer.Releases);
        Assert.Equal(new ScimAdmissionSnapshot(1, 1, 0, 0, 0), ScimAdmissionCounts.Of(observed.Permits));
        Assert.Equal(new ScimAsyncBacklog(1, 0, 0), observed.Recent);
        Assert.Equal(new ScimAsyncBacklog(1, 0, 0), observed.Aged);
        Assert.Null(observed.Record.Started);
        Assert.Null(observed.Record.Completed);
    }

    [Fact]
    public async Task Worker_AttemptCompletes_CostsOneClaimStatementAndNoRelease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(1, cancellationToken);
        _authority.CanRun = true;

        // Act
        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);
        await ResultAsync("AsyncResults/" + txn, cancellationToken);
        await using var blocking = await HoldPermitAsync(cancellationToken);
        var observed = await ObserveAsync(txn, cancellationToken);

        // Assert
        Assert.Equal(1, observer.Claims);
        Assert.Equal(0, observer.Releases);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), observed.Recent);
        Assert.NotNull(observed.Record.Started);
        Assert.NotNull(observed.Record.Completed);
    }

    // WHY: A failed attempt and its retry are one recovery scenario; the contract is that the failure withdraws the
    // claim so that the work waits again, and that the next attempt completes it exactly once.
    [Fact]
    public async Task Worker_AttemptFailsAfterItsClaim_WithdrawsTheClaimAndTheNextAttemptCompletes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(1, cancellationToken);
        observer.FailTheNextCreate();
        var (released, proceed) = observer.PauseAfter(ClaimStatement.Release);
        _authority.CanRun = true;

        // Act
        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);
        await released.WaitAsync(cancellationToken);
        Observation afterTheFailure;
        await using (await HoldPermitBehindTheWorkerAsync(proceed, cancellationToken))
        {
            afterTheFailure = await ObserveAsync(txn, cancellationToken);
        }

        await ResultAsync("AsyncResults/" + txn, cancellationToken);
        await using var blocking = await HoldPermitAsync(cancellationToken);
        var completed = await ObserveAsync(txn, cancellationToken);
        var users = await UserNamesAsync(cancellationToken);

        // Assert
        Assert.Equal(new ScimAsyncBacklog(1, 0, 0), afterTheFailure.Recent);
        Assert.Equal(new ScimAsyncBacklog(1, 0, 0), afterTheFailure.Aged);
        Assert.Null(afterTheFailure.Record.Started);
        Assert.Null(afterTheFailure.Record.Completed);
        Assert.Equal(2, observer.Claims);
        Assert.Equal(1, observer.Releases);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), completed.Recent);
        Assert.NotNull(completed.Record.Completed);
        Assert.Equal(["accepted"], users);
    }

    [Fact]
    public async Task NextInstance_ClaimOfAStoppedWorker_StaysAndReadsActiveOrStaleByItsAge()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (txn, admission, holder) = await StopTheWorkerInsideItsAttemptAsync(cancellationToken);
        await using var heldPermit = holder;

        // Act
        var observed = await ObserveAsync(txn, cancellationToken);
        var users = await UserNamesAsync(cancellationToken);

        // Assert
        // WHY: The only permit is the holder's, so the worker of this instance has not touched the work.
        Assert.Equal(new ScimAdmissionSnapshot(1, 1, 0, 0, 0), ScimAdmissionCounts.Of(observed.Permits));
        Assert.Equal(observed.Permits, admission.GetSnapshot());
        Assert.Equal(new ScimAsyncBacklog(0, 1, 0), observed.Recent);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 1), observed.Aged);
        Assert.NotNull(observed.Record.Started);
        Assert.Null(observed.Record.Completed);
        Assert.Empty(users);
    }

    // WHY: Stopping the worker inside its claimed attempt and starting the next instance is one recovery scenario;
    // the contract is that the next instance executes the stale claim exactly once, after the attempt of the stopped
    // worker can no longer be running.
    [Fact]
    public async Task NextInstance_WorkClaimedByAStoppedWorker_ExecutesItOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new LaterClock();
        var (txn, _, holder) = await StopTheWorkerInsideItsAttemptAsync(cancellationToken, clock);
        clock.Ahead = ScimTestBudget.Exceeded;
        var claimed = (await ObserveAsync(txn, cancellationToken)).Record.Started;

        // Act
        await holder.DisposeAsync();
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);
        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        var observed = await ObserveAsync(txn, cancellationToken);
        var users = await UserNamesAsync(cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var journal = await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.NotNull(claimed);
        Assert.Equal(
            "201",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());

        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), observed.Recent);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), observed.Aged);
        Assert.NotNull(observed.Record.Completed);
        Assert.True(claimed <= observed.Record.Started);
        Assert.Equal(["accepted"], users);
        Assert.Equal(1, journal);
    }

    // WHY: Reading the result while the work waits, then while it is claimed, is one sequence; the contract is that
    // both reads answer alike, so a caller cannot tell a waiting from a claimed operation.
    [Fact]
    public async Task GetAsyncResult_WorkWaitsThenIsClaimed_Answers202InBothStates()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(
            2,
            cancellationToken,
            builder => builder.Services.AddSingleton(
                new ScimAsyncOptions
                {
                    ConcealPending = false,
                    WorkerInterval = TimeSpan.FromMilliseconds(50),
                    RetryDelay = s_promptRetry,
                    MaximumRetryDelay = s_promptRetry,
                }));

        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);

        // Act
        // WHY: The caller cannot be restored yet, so the work waits unclaimed.
        using var whileWaiting = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        var waitingText = await whileWaiting.Content.ReadAsStringAsync(cancellationToken);
        var waiting = await ObserveAsync(txn, cancellationToken);
        var (claimed, proceed) = observer.PauseAfter(ClaimStatement.Claim);
        _authority.CanRun = true;
        await claimed.WaitAsync(cancellationToken);
        using var whileClaimed = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        var claimedText = await whileClaimed.Content.ReadAsStringAsync(cancellationToken);
        var active = await ObserveAsync(txn, cancellationToken);
        proceed.SetResult();
        var completed = await StatusAfterPendingAsync(
            "AsyncResults/" + txn,
            HttpStatusCode.Accepted,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, completed);
        Assert.Null(waiting.Record.Started);
        Assert.NotNull(active.Record.Started);
        Assert.Null(active.Record.Completed);
        Assert.Equal(HttpStatusCode.Accepted, whileWaiting.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, whileClaimed.StatusCode);
        Assert.True(whileWaiting.Headers.Contains("Set-Txn"));
        Assert.True(whileClaimed.Headers.Contains("Set-Txn"));
        Assert.Equal(waitingText, claimedText);
        Assert.Equal("", PendingAnswer(claimedText));
    }

    [Fact]
    public async Task GetAsyncResult_ConcealedWorkWaitsThenIsClaimed_Answers404InBothStates()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(
            2,
            cancellationToken,
            builder => builder.Services.AddSingleton(
                new ScimAsyncOptions
                {
                    ConcealPending = true,
                    WorkerInterval = TimeSpan.FromMilliseconds(50),
                    RetryDelay = s_promptRetry,
                    MaximumRetryDelay = s_promptRetry,
                }));

        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);

        // Act
        // WHY: The caller cannot be restored yet, so the work waits unclaimed.
        using var whileWaiting = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        var waitingText = await whileWaiting.Content.ReadAsStringAsync(cancellationToken);
        var waiting = await ObserveAsync(txn, cancellationToken);
        var (claimed, proceed) = observer.PauseAfter(ClaimStatement.Claim);
        _authority.CanRun = true;
        await claimed.WaitAsync(cancellationToken);
        using var whileClaimed = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        var claimedText = await whileClaimed.Content.ReadAsStringAsync(cancellationToken);
        var active = await ObserveAsync(txn, cancellationToken);
        proceed.SetResult();
        var completed = await StatusAfterPendingAsync(
            "AsyncResults/" + txn,
            HttpStatusCode.NotFound,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, completed);
        Assert.Null(waiting.Record.Started);
        Assert.NotNull(active.Record.Started);
        Assert.Null(active.Record.Completed);
        Assert.Equal(HttpStatusCode.NotFound, whileWaiting.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, whileClaimed.StatusCode);
        Assert.False(whileWaiting.Headers.Contains("Set-Txn"));
        Assert.False(whileClaimed.Headers.Contains("Set-Txn"));
        Assert.Equal(waitingText, claimedText);
        Assert.Equal("404|Asynchronous operation not found.|", PendingAnswer(claimedText));
    }

    /// <summary>Checks the body of a pending answer: a plain 404 error when concealed, otherwise empty.</summary>
    /// <summary>
    /// Describes a pending answer as status, detail and SCIM type separated by bars; an empty body stays empty.
    /// </summary>
    private static string PendingAnswer(
        string text
    )
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        using var error = JsonDocument.Parse(text);
        var root = error.RootElement;

        return root
                .GetProperty("status")
                .GetString()
            + "|"
            + root
                .GetProperty("detail")
                .GetString()
            + "|"
            + (root.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : string.Empty);
    }

    /// <summary>Reads the result until it no longer gives the pending answer and returns the final status.</summary>
    private async Task<HttpStatusCode> StatusAfterPendingAsync(
        string target,
        HttpStatusCode pending,
        CancellationToken cancellationToken
    )
    {
        // WHY: A concealed pending result answers 404 until the work completes, so the completion is awaited by its
        // status.
        while (true)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(30), cancellationToken);
            using var result = await SendAsync(HttpMethod.Get, target, cancellationToken);
            if (result.StatusCode != pending)
            {
                return result.StatusCode;
            }
        }
    }

    /// <summary>Sends a write that has to be accepted for later execution and returns its transaction.</summary>
    private async Task<string> AcceptAsync(
        string target,
        string body,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            target,
            new AsyncSend(body) { Async = true },
            cancellationToken);

        if (accepted.StatusCode != HttpStatusCode.Accepted)
        {
            throw new InvalidOperationException("The arranged write was not accepted.");
        }

        return accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }

    /// <summary>Reads the names of the stored users.</summary>
    private async Task<List<string>> UserNamesAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();

        return await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimUser>()
            .Select(user => user.UserName)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Starts the host again on its built-in budget, which the tests read through its snapshot.</summary>
    private async Task RestartWithLocalBudgetAsync(
        int capacity,
        CancellationToken cancellationToken,
        Action<WebApplicationBuilder>? configure = null
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton(
                        new ScimAdmissionOptions
                        {
                            Capacity = capacity,
                            AllowWaiting = true,
                            MaximumWait = s_admissionWait,
                        });

                    configure?.Invoke(builder);
                },
            },
            cancellationToken);
    }

    /// <summary>Starts the host again on its built-in budget with an observer of the worker's statements.</summary>
    private async Task<WorkerStatements> RestartObservedAsync(
        int capacity,
        CancellationToken cancellationToken,
        Action<WebApplicationBuilder>? configure = null
    )
    {
        var observer = new WorkerStatements();
        await RestartWithLocalBudgetAsync(
            capacity,
            cancellationToken,
            builder =>
            {
                builder.Services.AddDbContext<Host>(options => options.AddInterceptors(observer));
                configure?.Invoke(builder);
            });

        return observer;
    }

    private async Task<IScimAdmissionLease> HoldPermitAsync(
        CancellationToken cancellationToken
    ) => await ScimAdmission.EnterAsync(new DefaultHttpContext { RequestServices = App.Services }, cancellationToken);

    /// <summary>
    ///     Queues for the only permit while the held worker still has it, then lets the worker go on, so that the
    ///     permit passes to the caller before the worker can start another attempt.
    /// </summary>
    private async Task<IScimAdmissionLease> HoldPermitBehindTheWorkerAsync(
        TaskCompletionSource proceed,
        CancellationToken cancellationToken
    )
    {
        var holding = HoldPermitAsync(cancellationToken);

        // WHY: The entry joins the queue at its own pace, so the snapshot is read until it shows the waiter; the
        // worker cannot return its permit before it is let go.
        while (ScimAdmission.GetSnapshot(App.Services) is { Waiting: 0 })
        {
            await Task.Delay(10, cancellationToken);
        }

        proceed.SetResult();

        return await holding;
    }

    /// <summary>
    ///     Accepts one create, stops the host while its worker is inside the claimed attempt, and starts the next
    ///     instance on a budget whose only permit the returned holder keeps from its worker.
    /// </summary>
    private async Task<(string Txn, ScimLocalAdmission Admission, IScimAdmissionLease Holder)>
        StopTheWorkerInsideItsAttemptAsync(
            CancellationToken cancellationToken,
            TimeProvider? clock = null
        )
    {
        var observer = await RestartObservedAsync(1, cancellationToken);
        var (claimed, _) = observer.PauseAfter(ClaimStatement.Claim);
        _authority.CanRun = true;
        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);
        await claimed.WaitAsync(cancellationToken);
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                MaximumWait = s_admissionWait,
            },
            TimeProvider.System);

        var holder = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder => builder.Services.AddSingleton<IScimAdmissionCoordinator>(admission),
            },
            cancellationToken);

        return (txn, admission, holder);
    }

    /// <summary>Reads the three diagnostic sources: permits, backlog by claim age, and the stored operation.</summary>
    private async Task<Observation> ObserveAsync(
        string txn,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var record = await store.FindResultAsync(txn, s_original, cancellationToken);

        return new Observation(
            ScimAdmission.GetSnapshot(App.Services),

            // A claim is recent against the earliest instant and aged against the latest one.
            await store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken),
            await store.GetBacklogAsync(DateTimeOffset.MaxValue, cancellationToken),
            record ?? throw new InvalidOperationException("The accepted operation is missing."));
    }

    /// <summary>The system clock, moved ahead by the time a case sets.</summary>
    private sealed class LaterClock : TimeProvider
    {
        internal TimeSpan Ahead { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    private sealed record Observation(
        ScimAdmissionSnapshot? Permits,
        ScimAsyncBacklog Recent,
        ScimAsyncBacklog Aged,
        ScimAsyncRecord Record
    );
}
