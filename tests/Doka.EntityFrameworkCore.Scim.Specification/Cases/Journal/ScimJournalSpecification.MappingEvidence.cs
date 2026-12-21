namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_WithoutTheMappingGrant_ReturnsNoMappingEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var delivered = await DeliveredAccount.ArrangeAsync(rig);

        // Act
        var history = await delivered.ReadAsync();

        // Assert
        Assert.Empty(
            Assert.Single(history.Entries)
                .Mappings);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_WithTheMappingGrant_ReturnsTheDeliveryEvidenceOfTheMapping(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var delivered = await DeliveredAccount.ArrangeAsync(rig);
        delivered.Policy.RevealMappings = true;

        // Act
        var history = await delivered.ReadAsync();

        // Assert
        var evidence = Assert.Single(
            Assert.Single(history.Entries)
                .Mappings);

        Assert.Equal(("rights", 4), (evidence.Mapping, evidence.Generation));
        Assert.Equal(
            (await rig
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Id,
            evidence.EvidenceId);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_AfterTheDestinationReceiptIsRemoved_ReturnsTheSameEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var delivered = await DeliveredAccount.ArrangeAsync(rig);
        delivered.Policy.RevealMappings = true;
        var before = (await delivered.ReadAsync())
            .Entries
            .Single()
            .Mappings
            .Single();

        await rig
            .Db
            .Set<ScimDeliveryMessage>()
            .ExecuteDeleteAsync(TestCancellationToken);

        // Act
        var history = await delivered.ReadAsync();

        // Assert
        Assert.Equal(
            before,
            Assert.Single(
                Assert.Single(history.Entries)
                    .Mappings));
    }

    /// <summary>
    /// An account whose creation a delivery mapping of generation 4 recorded; the audit policy reveals mappings only
    /// when the case says so.
    /// </summary>
    private sealed class DeliveredAccount
    {
        private readonly string _id;
        private readonly EfScimJournal<DbContext> _journal;

        private DeliveredAccount(
            AuditPolicy policy,
            EfScimJournal<DbContext> journal,
            string id
        )
        {
            Policy = policy;
            _journal = journal;
            _id = id;
        }

        internal AuditPolicy Policy { get; }

        internal static async Task<DeliveredAccount> ArrangeAsync(
            JournalRig rig
        )
        {
            var policy = new AuditPolicy();
            var delivery = new ScimDeliveryMapping<DbContext>(
                new ScimDeliveryProfile(
                    "tenant",
                    "feed",
                    "app",
                    "rights",
                    4,
                    UserType,
                    []));

            var store = rig.Store(policy, [delivery]);
            var account = await store.CreateUserAsync(
                ScimJournalValues.AuditScope,
                new ScimUserCreate("record-links"),
                TestCancellationToken);

            return new DeliveredAccount(policy, rig.Journal(store, policy), account.Id);
        }

        internal Task<ScimJournalPage> ReadAsync() => _journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            _id,
            0,
            10,
            null,
            null,
            TestCancellationToken);
    }
}
