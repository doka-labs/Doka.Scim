using Doka.Scim.Protocol.Auditing;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The access observations of a file run and of the calls a host makes inside its own process.</summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_NewUser_RecordsTheSearchAndTheCreationUnderTheIdOfTheRun(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        // WHY: The observations hold timestamps and ids, whose digits can match a key of digits by chance.
        await RunAsync(
            lab,
            Snapshot([User(1, "employee-1001", "anna")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        var observations = lab.Audit.Observations;
        Assert.Equal(
            [("Search", "Completed", null), ("Post", "Completed", "Committed")],
            observations.Select(entry => (entry.Operation, entry.Outcome, entry.ResourceEffect)));

        Assert.All(
            observations,
            entry => Assert.Equal(
                (ScimAccessOrigin.File, true, "tenant", "inventory", "importer", null),
                (entry.Origin, entry.Authenticated, entry.Tenant, entry.Source, entry.Actor, entry.HttpStatus)));

        Assert.Single(
            observations
                .Select(entry => entry.CorrelationId)
                .Distinct());

        Assert.DoesNotContain("employee-1001", JsonSerializer.Serialize(observations), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_LowerRankChangingAValueOfAHigherRank_RecordsADeniedPatch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot([User(1, "1001", "anna")]), ScimSourceSyncMode.Changes, cancellationToken);
        var lower = new ScimFileChannel(
            ScimFileLab.BlindChannel,
            Definition()
                .Users,
            ScimSourceRemoval.Deactivate);

        lab.Audit.Clear();

        // Act
        await lab.RunAsync(
            lower,
            Snapshot([User(1, "1001", "anna-renamed")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        var write = lab.Audit.Observations[^1];
        Assert.NotEqual("Search", write.Operation);
        Assert.Equal("Denied", write.Outcome);
        Assert.NotEqual("Committed", write.ResourceEffect);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_AuditConsumerFails_StillImportsTheRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        lab.Audit.Fails = true;

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created)], Rows(report));
        Assert.Single(await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CallOfTheHost_RecordsOneLocalCommittedCreation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);

        // Assert
        var entry = Assert.Single(lab.Audit.Observations);
        Assert.Equal(
            (ScimAccessOrigin.Local, "Post", "Completed", "Committed"),
            (entry.Origin, entry.Operation, entry.Outcome, entry.ResourceEffect));

        Assert.Equal(
            ("tenant", "inventory", "importer", false),
            (entry.Tenant, entry.Source, entry.Actor, entry.Authenticated));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_CallOfTheHostThatChangesNothing_RecordsNoChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        var operations = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                 "Operations":[{"op":"replace","path":"userName","value":"anna"}]}
                """u8.ToArray(),
            ScimFileLab.UserType);

        lab.Audit.Clear();

        // Act
        await lab.CallAsync((services, scope) => services
            .GetRequiredService<IScimResourceService>()
            .PatchAsync(scope, ScimFileLab.UserType, id, operations, null, cancellationToken));

        // Assert
        var entry = Assert.Single(lab.Audit.Observations);
        Assert.Equal(("Patch", "Completed", "NoChange"), (entry.Operation, entry.Outcome, entry.ResourceEffect));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_CallOfTheHostForAMissingResource_RecordsAnUnavailableRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        await lab.CallAsync((services, scope) => services
            .GetRequiredService<IScimResourceService>()
            .GetAsync(scope, ScimFileLab.UserType, "missing", cancellationToken));

        // Assert
        var entry = Assert.Single(lab.Audit.Observations);
        Assert.Equal(("Get", "Unavailable", null), (entry.Operation, entry.Outcome, entry.ResourceEffect));
        Assert.DoesNotContain("missing", JsonSerializer.Serialize(entry), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_CallOfTheHost_RecordsOneLocalSearch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        lab.Audit.Clear();

        // Act
        var page = await lab.CallAsync((services, scope) => services
            .GetRequiredService<IScimIdentitySearch>()
            .SearchAsync(
                new ScimIdentitySearchRequest(
                    scope,
                    ScimFileLab.UserType,
                    null,
                    null,
                    false,
                    1,
                    10,
                    true,
                    null,
                    (_, _) => true,
                    null,
                    CanReadSchema: _ => true),
                cancellationToken));

        // Assert
        Assert.Equal(1, page.TotalResults);
        var entry = Assert.Single(lab.Audit.Observations);
        Assert.Equal(
            (ScimAccessOrigin.Local, "Search", "Completed", "importer"),
            (entry.Origin, entry.Operation, entry.Outcome, entry.Actor));
    }
}
