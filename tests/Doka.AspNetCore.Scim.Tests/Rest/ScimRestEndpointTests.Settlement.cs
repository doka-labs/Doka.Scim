using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string StoreText = "grace.hopper@example.com";

    [Fact]
    public async Task Post_ReceiptCannotBeStoredAfterTheCommit_ReturnsTheCreatedRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy
            {
                Log = log,
                ConfigureServices = services => services.Replace(
                    ServiceDescriptor.Singleton<IScimIdempotencyStore, UnsettledStore>()),
            });

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            cancellationToken,
            Grace,
            idempotencyKey: "\"client-key\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal([4032], SettlementEvents(log));
        AssertNoStoreText(log);
    }

    [Fact]
    public async Task Post_ReservationCannotBeReleasedAfterARefusal_ReturnsTheRefusal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy
            {
                Log = log,
                ConfigureServices = services => services.Replace(
                    ServiceDescriptor.Singleton<IScimIdempotencyStore, UnsettledStore>()),
            });

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/groups/G-1",
            cancellationToken,
            Team,
            idempotencyKey: "\"client-key\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal([4033], SettlementEvents(log));
        AssertNoStoreText(log);
    }

    [Fact]
    public async Task Patch_RequestOutlivesItsKey_KeepsTheReceiptOfTheRequestThatReservedItAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new MovableClock();
        var log = new ScimTestLog();
        var gate = new SettlementGate();
        await using var host = await StartWithRetentionAsync(clock, cancellationToken, gate, log);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        var first = gate.Hold();
        var late = host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename, null, "\"k-1\"");
        await first.Reached.Task.WaitAsync(cancellationToken);
        clock.Advance(TimeSpan.FromMinutes(90));
        var second = gate.Hold();
        const string other = """{"display":"Robert"}""";
        var current = host.SendAsync(HttpMethod.Patch, "/users/P-2", cancellationToken, other, null, "\"k-1\"");
        await second.Reached.Task.WaitAsync(cancellationToken);

        // Act
        first.Continue.SetResult();
        var lateAnswer = await late;
        second.Continue.SetResult();
        var currentAnswer = await current;

        // Assert
        var retry = await host.SendAsync(HttpMethod.Patch, "/users/P-2", cancellationToken, other, null, "\"k-1\"");
        Assert.Equal((HttpStatusCode.OK, "Renamed"), (lateAnswer.Status, Text(lateAnswer.Body, "display")));
        Assert.Equal((HttpStatusCode.OK, "Robert"), (currentAnswer.Status, Text(currentAnswer.Body, "display")));
        Assert.Equal((HttpStatusCode.OK, currentAnswer.Text), (retry.Status, retry.Text));
        Assert.Equal([4034], SettlementEvents(log));
    }

    [Fact]
    public async Task Patch_ReceiptWasLostAndTheFieldChangedLater_KeepsTheLaterValueOnEveryRetry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var gate = new SettlementGate();
        await using var host = await StartWithRetentionAsync(new MovableClock(), cancellationToken, gate);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var before = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        var held = gate.Hold();
        held.Continue.SetException(new TimeoutException("The store does not answer."));
        await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename, null, "\"k-1\"");
        await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, """{"display":"Later"}""");

        // Act
        var sameKey = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename, null, "\"k-1\"");

        var newKey = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            null,
            "\"k-2\"",
            ifMatch: before.EntityTag);

        // Assert
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, sameKey.Status);
        Assert.Equal(HttpStatusCode.PreconditionFailed, newKey.Status);
        Assert.Equal("Later", Text(read.Body, "display"));
    }

    private static void AssertNoStoreText(
        ScimTestLog log
    )
    {
        var entry = Assert.Single(log.Entries, item => item.EventId is 4032 or 4033);
        Assert.Contains(typeof(TimeoutException).FullName ?? string.Empty, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(StoreText, entry.Message + entry.Details, StringComparison.Ordinal);
    }

    /// <summary>A failure that carries the same text in its message, its data and its inner exception.</summary>
    private static TimeoutException StoreFailure()
    {
        return new TimeoutException(StoreText, new InvalidOperationException(StoreText))
        {
            Data = { ["key"] = StoreText },
        };
    }

    private static int[] SettlementEvents(
        ScimTestLog log
    ) => log
        .Entries
        .Select(entry => entry.EventId)
        .Where(id => id is 4032 or 4033 or 4034)
        .ToArray();

    /// <summary>Holds the settlement of the next request until the test lets it continue or fail.</summary>
    private sealed class SettlementGate
    {
        private readonly ConcurrentQueue<HeldSettlement> _held = new();

        internal HeldSettlement Hold()
        {
            var held = new HeldSettlement();
            _held.Enqueue(held);

            return held;
        }

        internal async Task PassAsync()
        {
            if (_held.TryDequeue(out var held))
            {
                held.Reached.SetResult();
                await held.Continue.Task;
            }
        }
    }

    private sealed class HeldSettlement
    {
        internal TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Passes every call to the store of the host and stops at the gate before a receipt is stored.</summary>
    private sealed class GatedStore : IScimIdempotencyStore
    {
        private readonly SettlementGate _gate;
        private readonly IScimIdempotencyStore _inner;

        internal GatedStore(
            IScimIdempotencyStore inner,
            SettlementGate gate
        )
        {
            _inner = inner;
            _gate = gate;
        }

        public Task<ScimIdempotencyEntry?> ReserveAsync(
            string key,
            Guid claim,
            byte[] fingerprint,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken
        ) => _inner.ReserveAsync(key, claim, fingerprint, expiresAt, cancellationToken);

        public async Task<bool> CompleteAsync(
            string key,
            Guid claim,
            ScimIdempotencyReceipt receipt,
            CancellationToken cancellationToken
        )
        {
            await _gate.PassAsync();

            return await _inner.CompleteAsync(key, claim, receipt, cancellationToken);
        }

        public Task<bool> ReleaseAsync(
            string key,
            Guid claim,
            CancellationToken cancellationToken
        ) => _inner.ReleaseAsync(key, claim, cancellationToken);
    }

    private sealed class UnsettledStore : IScimIdempotencyStore
    {
        public Task<ScimIdempotencyEntry?> ReserveAsync(
            string key,
            Guid claim,
            byte[] fingerprint,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimIdempotencyEntry?>(null);

        public Task<bool> CompleteAsync(
            string key,
            Guid claim,
            ScimIdempotencyReceipt receipt,
            CancellationToken cancellationToken
        ) => throw StoreFailure();

        public Task<bool> ReleaseAsync(
            string key,
            Guid claim,
            CancellationToken cancellationToken
        ) => throw StoreFailure();
    }
}
