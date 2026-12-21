using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The file channel as the main source of a customer without SCIM: every run brings the Users and Groups to the state
/// of the file through the SCIM operations, and the key of a record becomes the externalId of its resource.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimFileChannelSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_NewSource_CreatesTheUsersWithTheirKeyAsExternalId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created), (2L, ScimSourceSyncOutcome.Created)], Rows(report));

        var stored = await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken);
        Assert.Equal(
            ["1001", "1002"],
            stored
                .Select(resource => resource.ExternalId)
                .Order(StringComparer.Ordinal));

        var anna = await GetAsync(lab, ScimIdentityResourceTypes.User, Id(report, 1), cancellationToken);
        Assert.Equal(
            "anna",
            anna
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "1001",
            anna
                .GetProperty("externalId")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_SameFileAgain_ReportsUnchangedAndKeepsTheRevisions(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var file = Snapshot([User(1, "1001", "anna")], [Group(1, "g1", "Staff", "1001")]);
        await RunAsync(lab, file, ScimSourceSyncMode.Complete, cancellationToken);
        var before = await ReadAsync(lab, null, cancellationToken);

        // Act
        var report = await RunAsync(lab, file, ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        Assert.All(report.Results, result => Assert.Equal(ScimSourceSyncOutcome.Unchanged, result.Outcome));
        Assert.Equal(2, report.Results.Length);
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChangedRow_ReplacesTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var first = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna.berg")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        Assert.Equal(Id(first, 1), Id(report, 1));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, Id(report, 1), cancellationToken);
        Assert.Equal(
            "anna.berg",
            user
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChangeRowWithAnInactiveUser_DeactivatesTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1002", "ben", active: false)]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        var ben = await GetAsync(lab, ScimIdentityResourceTypes.User, Id(report, 1), cancellationToken);
        Assert.False(
            ben
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(2, (await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken)).Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ScopeWithoutTheGrantOfAMappedField_ReportsDeniedAndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        lab.CanWriteField = (_, field) => !field.StartsWith("name", StringComparison.Ordinal);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Denied)], Rows(report));
        Assert.Empty(await ReadAsync(lab, null, cancellationToken));
    }
}
