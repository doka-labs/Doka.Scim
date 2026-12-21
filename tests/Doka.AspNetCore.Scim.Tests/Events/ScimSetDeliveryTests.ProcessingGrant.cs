using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData("revoked", 404)]
    [InlineData("disclosure", 403)]
    [InlineData("actor", 403)]
    [InlineData("incarnation", 403)]
    [InlineData("verification-key", 400)]
    [InlineData("event-policy", 400)]
    public async Task Process_GrantChangedBeforeTheHandlerRuns_ThrowsWithoutInvokingTheHandler(
        string change,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var id = await ArrangeReceivedAsync(host, cancellationToken);
        var authority = await ArrangeGrantChangeAsync(host, change, otherKey, cancellationToken);
        var subject = ActivatorUtilities.CreateInstance<ScimSetFeedService>(host.Scoped<IServiceProvider>(), authority);
        var handler = new RecordingHandler(host.Db);

        // Act
        var error = await Record.ExceptionAsync(() => subject.ProcessAsync(
            host.Actor,
            "account",
            id,
            handler.ApplyAsync,
            cancellationToken));

        var pending = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);
        var applied = await host.Db.Applied.AnyAsync(cancellationToken);

        // Assert
        Assert.Equal(
            status,
            Assert.IsType<ScimProtocolException>(error, exactMatch: false)
                .Status);

        Assert.All(authority.Operations, operation => Assert.Equal(ScimSetFeedOperation.Process, operation));
        Assert.NotEmpty(authority.RechecksInsideTransaction);
        Assert.All(authority.RechecksInsideTransaction, Assert.True);
        Assert.Equal(0, handler.Invocations);
        Assert.NotNull(pending);
        Assert.Null(pending.Processed);
        Assert.Null(pending.ResultRevision);
        Assert.False(applied);
    }

    [Theory]
    [InlineData("revoked", 404)]
    [InlineData("disclosure", 403)]
    [InlineData("actor", 403)]
    [InlineData("incarnation", 403)]
    [InlineData("verification-key", 400)]
    [InlineData("event-policy", 400)]
    public async Task Process_UnchangedGrantAfterARefusedAttempt_ReturnsTrue(
        string change,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var id = await ArrangeReceivedAsync(host, cancellationToken);
        var handler = new RecordingHandler(host.Db);
        await ArrangeRefusedProcessingAsync(
            host,
            change,
            status,
            otherKey,
            id,
            handler,
            cancellationToken);

        // Act
        var processed = await host.Feeds.ProcessAsync(host.Actor, "account", id, handler.ApplyAsync, cancellationToken);

        // Assert
        Assert.True(processed);
    }

    [Theory]
    [InlineData("revoked", 404)]
    [InlineData("disclosure", 403)]
    [InlineData("actor", 403)]
    [InlineData("incarnation", 403)]
    [InlineData("verification-key", 400)]
    [InlineData("event-policy", 400)]
    public async Task Process_EventResumedAndProcessedAfterARefusedAttempt_ReturnsFalseAndKeepsOneResult(
        string change,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var id = await ArrangeReceivedAsync(host, cancellationToken);
        var handler = new RecordingHandler(host.Db);
        await ArrangeRefusedProcessingAsync(
            host,
            change,
            status,
            otherKey,
            id,
            handler,
            cancellationToken);

        Arranged(
            await host.Feeds.ProcessAsync(host.Actor, "account", id, handler.ApplyAsync, cancellationToken),
            "the event was processed");

        // Act
        var repeated = await host.Feeds.ProcessAsync(host.Actor, "account", id, handler.ApplyAsync, cancellationToken);

        var applied = await host.Db.Applied.CountAsync(cancellationToken);
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.False(repeated);
        Assert.Equal(1, handler.Invocations);
        Assert.Equal(1, applied);
        Assert.Equal(
            "local-rev",
            Assert.IsType<ScimSetEvidence>(evidence, exactMatch: false)
                .ResultRevision);
    }

    private static async Task<string> ArrangeReceivedAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        Arranged(await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken), "the event was sent");

        return id;
    }

    private static async Task<ProcessingGrantChange> ArrangeGrantChangeAsync(
        SetHost host,
        string change,
        ECDsa otherKey,
        CancellationToken cancellationToken
    )
    {
        var original = await host.GrantAsync("account", ScimSetFeedOperation.Process, cancellationToken);
        var changed = change switch
        {
            "revoked" => null,
            "disclosure" => original with { Feed = original.Feed with { DisclosureRevision = "updated" } },
            "actor" => original with
            {
                Feed = original.Feed with
                {
                    Scope = new ScimProvisioningScope("normal", "source", "different-actor"),
                },
            },
            "incarnation" => original with { Feed = original.Feed with { Incarnation = "next" } },
            "verification-key" => original with { VerificationKey = new ECDsaSecurityKey(otherKey) },
            "event-policy" => original with { EventPolicy = new ScimSetEventPolicy { PermitsEvent = _ => false } },
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        return new ProcessingGrantChange(host.Db, original, changed);
    }

    private static async Task ArrangeRefusedProcessingAsync(
        SetHost host,
        string change,
        int status,
        ECDsa otherKey,
        string id,
        RecordingHandler handler,
        CancellationToken cancellationToken
    )
    {
        var authority = await ArrangeGrantChangeAsync(host, change, otherKey, cancellationToken);
        var subject = ActivatorUtilities.CreateInstance<ScimSetFeedService>(host.Scoped<IServiceProvider>(), authority);
        await ArrangeRefusalAsync(
            () => subject.ProcessAsync(host.Actor, "account", id, handler.ApplyAsync, cancellationToken),
            status);
    }

    private sealed class RecordingHandler
    {
        private readonly Host _db;

        public RecordingHandler(
            Host db
        )
        {
            _db = db;
        }

        internal int Invocations { get; private set; }

        internal Task<ScimSetProcessingProof> ApplyAsync(
            JsonElement claims,
            CancellationToken cancellationToken
        )
        {
            Invocations++;
            _db.Applied.Add(new AppliedEvent { Id = Assert.IsType<string>(Text(claims, "jti"), exactMatch: false) });

            return Task.FromResult(new ScimSetProcessingProof("local-rev"));
        }
    }

    private sealed class ProcessingGrantChange : IScimSetFeedAuthority
    {
        private readonly ScimSetFeedGrant? _current;
        private readonly Host _db;
        private readonly ScimSetFeedGrant _initial;

        private int _calls;

        public ProcessingGrantChange(
            Host db,
            ScimSetFeedGrant initial,
            ScimSetFeedGrant? current
        )
        {
            _db = db;
            _initial = initial;
            _current = current;
        }

        internal ConcurrentQueue<ScimSetFeedOperation> Operations { get; } = new();
        internal ConcurrentQueue<bool> RechecksInsideTransaction { get; } = new();

        public Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        )
        {
            Operations.Enqueue(operation);
            if (Interlocked.Increment(ref _calls) == 1)
            {
                return Task.FromResult<ScimSetFeedGrant?>(_initial);
            }

            RechecksInsideTransaction.Enqueue(_db.Database.CurrentTransaction is not null);

            return Task.FromResult(_current);
        }
    }
}
