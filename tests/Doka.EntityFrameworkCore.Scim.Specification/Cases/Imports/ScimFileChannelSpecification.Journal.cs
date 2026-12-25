using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>How the journal names a run for memberships, deletions and readers of the public journal.</summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_GroupWithMembers_JournalsTheGroupAndTheMembershipUnderItsRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Definition(),
            Snapshot([User(1, "1001", "anna")], [Group(2, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            "group-run");

        // Assert
        var group = Assert.Single(report.Results, result => result.Kind == ScimSourceSyncKind.Group);
        var entries = (await lab.ReadJournalAsync(cancellationToken))
            .Where(entry => entry.OperationId == group.OperationId)
            .ToArray();

        Assert.Contains(entries, entry => entry.ResourceId == group.ResourceId);
        Assert.Contains(entries, entry => entry.Operation == "membership");
        Assert.All(entries, entry => Assert.Equal(("group-run", 2L), (entry.RunId, entry.RunPosition ?? 0)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_DeletedUser_ReportsTheOperationOfItsJournalEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var definition = Definition(ScimSourceRemoval.Delete);
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            definition);

        // Act
        var report = await lab.RunAsync(
            definition,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            "delete-run");

        // Assert
        var removal = Assert.Single(report.Results, result => result.Position is null);
        var entry = Assert.Single(await lab.ReadJournalAsync(cancellationToken), entry => entry.RunId == "delete-run");

        Assert.Equal(ScimSourceSyncOutcome.Deleted, removal.Outcome);
        Assert.Equal((entry.ResourceId, entry.OperationId), (removal.ResourceId, removal.OperationId));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_HistoryOfAnImportedUser_NamesTheRunAndTheRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(
            database,
            cancellationToken,
            configureServices: services => services.AddSingleton<ScimJournalPolicy>(new HistoryReader()));

        var report = await lab.RunAsync(
            Definition(),
            Snapshot([User(7, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            "night-42");

        var id = Assert.Single(report.Results)
            .ResourceId;

        Assert.NotNull(id);
        var entry = Assert.Single(await lab.ReadJournalAsync(cancellationToken));
        await using var services = lab.CreateScope();

        // Act
        var page = await services
            .ServiceProvider
            .GetRequiredService<IScimJournal>()
            .ReadAsync(
                new ScimProvisioningScope(entry.TenantId, entry.SourceId, "auditor"),
                entry.ResourceType,
                id,
                0,
                10,
                null,
                null,
                cancellationToken);

        // Assert
        var revision = Assert.Single(page.Entries);
        Assert.Equal(("night-42", 7L), (revision.RunId, revision.RunPosition ?? 0));
    }

    private sealed class HistoryReader : ScimJournalPolicy
    {
        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => permission == ScimJournalAction.ReadHistory;
    }
}
