using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    [Fact]
    public async Task PostBulk_IndependentPatchesOnAMappedWriterWhoseOwnProofHolds_RunsBothUnderTheHostLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var effects = new StagedEffects();
        var proof = new HostProof { Independent = true };
        await using var host = await StartWithHostProofAsync(effects, proof, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, proof.Asked);
        Assert.Equal(3, proof.Writers);
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(s_pairOrder, writes.Events.Take(4));
        Assert.Equal(ids.Order(StringComparer.Ordinal), effects.Staged.Order(StringComparer.Ordinal));
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesOnAMappedWriterWhoseOwnProofFails_UpdatesBothInRequestOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var effects = new StagedEffects();
        var proof = new HostProof { Independent = false };
        await using var host = await StartWithHostProofAsync(effects, proof, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, proof.Asked);
        AssertDeclinedPairRanSerially(host, writes);
        Assert.Equal(ids, effects.Staged);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_PairProofUnavailable_Reports503ForTheFirstOperationAndRunsTheSecond()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var proof = new HostProof
        {
            Failure = new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The proof is unavailable."),
        };

        await using var host = await StartWithHostProofAsync(new StagedEffects(), proof, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(["503", "200"], Statuses(result.Operations));
        Assert.Equal([1, 2], ids.Select(id => stored[id].Revision));
        Assert.False(host.Isolation.Held);
    }

    [Fact]
    public async Task PostBulk_PairProofThrows_Reports500ForTheFirstOperationAndRunsTheSecond()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var proof = new HostProof { Failure = new InvalidOperationException("The proof failed.") };
        await using var host = await StartWithHostProofAsync(new StagedEffects(), proof, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(["500", "200"], Statuses(result.Operations));
        Assert.Equal([1, 2], ids.Select(id => stored[id].Revision));
        Assert.False(host.Isolation.Held);
    }

    [Fact]
    public async Task PostBulk_PairProofRefusesTheInput_UpdatesBothInRequestOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var proof = new HostProof
        {
            Failure = new ScimProtocolException(ScimHttpStatusCodes.BadRequest, "invalidValue", "Unreadable."),
        };

        await using var host = await StartWithHostProofAsync(new StagedEffects(), proof, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);

        // Assert
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
    }

    private static Task<BulkHost> StartWithHostProofAsync(
        StagedEffects effects,
        HostProof proof,
        CancellationToken cancellationToken
    ) => BulkHost.StartAsync(
        builder =>
        {
            builder.Services.AddSingleton<IScimResourceMapping<HostContext>>(effects);
            builder.Services.AddSingleton(proof);
            builder.Services.AddScoped<IScimResourceService, ProvingWriter>();
        },
        cancellationToken);

    private sealed class HostProof
    {
        private int _asked;
        private int _writers;
        internal Exception? Failure { get; init; }
        internal bool Independent { get; init; }
        internal int Asked => Volatile.Read(ref _asked);
        internal int Writers => Volatile.Read(ref _writers);

        internal bool Answer(
            params object[] writers
        )
        {
            Interlocked.Increment(ref _asked);
            Volatile.Write(
                ref _writers,
                writers
                    .Distinct(ReferenceEqualityComparer.Instance)
                    .Count());

            return Failure is { } failure
                ? throw failure
                : Independent;
        }
    }

    // WHY: The host knows the effects of its own mapping; it puts its own proof in front of the store, whose
    // built-in proof declines every writer that carries a mapping.
    private sealed class ProvingWriter : PlainWriter, IScimBulkResourceIsolation
    {
        private readonly HostProof _proof;

        public ProvingWriter(
            EfScimStore<HostContext> inner,
            HostProof proof
        ) : base(inner)
        {
            _proof = proof;
        }

        public bool CanExecutePair(
            ScimBulkCommand command,
            IScimBulkResourceIsolation other,
            ScimBulkCommand otherCommand
        ) => false;

        public Task<bool> CanExecuteScopedPairAsync(
            string tenantId,
            string sourceId,
            ScimBulkCommand first,
            IScimBulkResourceIsolation firstWriter,
            ScimBulkCommand second,
            IScimBulkResourceIsolation secondWriter,
            CancellationToken cancellationToken
        ) => Task.FromResult(_proof.Answer(this, firstWriter, secondWriter));
    }
}
