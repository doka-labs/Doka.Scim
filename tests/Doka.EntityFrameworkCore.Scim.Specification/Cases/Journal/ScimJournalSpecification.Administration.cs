namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task EraseOrSetRetentionAsync_GrantWithdrawnAfterTheSave_Returns403(
        int databaseLevel,
        int efLevel,
        bool erase
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var (journal, policy, userId) = await ArrangeWithdrawnAfterSaveAsync(rig);

        // Act
        var error = await Record.ExceptionAsync(() => ChangeAdministrationAsync(journal, erase, userId));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.True(policy.Revoked);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task EraseOrSetRetentionAsync_GrantWithdrawnAfterTheSave_KeepsTheInventoryPolicyAndTheEntry(
        int databaseLevel,
        int efLevel,
        bool erase
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var (journal, _, userId) = await ArrangeWithdrawnAfterSaveAsync(rig);

        // Act
        _ = await Record.ExceptionAsync(() => ChangeAdministrationAsync(journal, erase, userId));

        // Assert
        await using var reader = new DbContext(rig.Options);
        var inventory = await reader
            .Set<ScimJournalInventory>()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(
            (TimeSpan.FromDays(90)
                .Ticks, 0, null),
            (inventory.RetentionTicks, inventory.PrivacyRemoved, inventory.LastRemovalTicks));

        Assert.Equal(
            userId,
            (await reader
                .Set<ScimJournalEntry>()
                .SingleAsync(TestCancellationToken)).ResourceId);
    }

    [Theory]
    [DatabaseLines(true, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(false, false)]
    public async Task ReadOrGetRetentionAsync_GrantExpiringDuringTheDatabaseRead_Returns403AfterOneRead(
        int databaseLevel,
        int efLevel,
        bool history,
        bool populated
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var store = rig.Store();
        var id = populated
            ? (await store.CreateUserAsync(
                ScimJournalValues.AuditScope,
                new ScimUserCreate("audit-subject"),
                TestCancellationToken)).Id
            : "absent";

        var journal = rig.Journal(store, new GrantUntilRead(rig.Observer));
        rig.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => history
            ? journal.ReadAsync(
                ScimJournalValues.AuditScope,
                "User",
                id,
                0,
                10,
                null,
                null,
                TestCancellationToken)
            : journal.GetRetentionAsync(ScimJournalValues.AuditScope, TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Single(rig.Observer.Reads);
    }

    /// <summary>Creates a journaled user and a journal whose audit grant is withdrawn by the next save.</summary>
    private static async Task<(EfScimJournal<DbContext> Journal, AuditPolicy Policy, string UserId)>
        ArrangeWithdrawnAfterSaveAsync(
            JournalRig rig
        )
    {
        var store = rig.Store();
        var user = await store.CreateUserAsync(
            ScimJournalValues.AuditScope,
            new ScimUserCreate("audit-subject"),
            TestCancellationToken);

        var policy = new AuditPolicy();
        rig.Db.SavedChanges += (_, _) => policy.Revoked = true;

        return (rig.Journal(store, policy), policy, user.Id);
    }

    private static Task ChangeAdministrationAsync(
        EfScimJournal<DbContext> journal,
        bool erase,
        string userId
    ) => erase
        ? journal.EraseAsync(ScimJournalValues.AuditScope, "User", userId, 1, TestCancellationToken)
        : journal.SetRetentionAsync(ScimJournalValues.AuditScope, TimeSpan.FromDays(1), TestCancellationToken);
}
