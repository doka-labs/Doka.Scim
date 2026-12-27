using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChannelThatReadsNoField_FindsTheUserAndReportsEachChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var id = await lab.CreateUserAsync(
            "{\"schemas\":[\""
            + ScimIdentitySchemas.User.Id
            + "\",\""
            + enterprise
            + "\"],\"userName\":\"anna\",\""
            + enterprise
            + "\":{\"employeeNumber\":\"4711\"}}",
            cancellationToken);

        var definition = new ScimFileChannel(
            ScimFileLab.UnreadingChannel,
            new ScimFileResource(
                new ScimImportMap(
                    ScimIdentityResourceTypes.User,
                    [new ScimImportField(["cost"], new ScimFilterPath(enterprise, "costCenter", null))]),
                ["number"],
                new ScimFilterPath(enterprise, "employeeNumber", null)),
            ScimSourceRemoval.Deactivate);

        // Act
        var written = await RunFileAsync("""{"number":"4711","cost":"C-1"}""");
        var stored = CostCenter(await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken));
        var repeated = await RunFileAsync("""{"number":"4711","cost":"C-1"}""");
        var cleared = await RunFileAsync();

        // Assert
        Assert.Equal(
            [ScimSourceSyncOutcome.Updated, ScimSourceSyncOutcome.Unchanged, ScimSourceSyncOutcome.Cleared],
            [written, repeated, cleared]);

        Assert.Equal("C-1", stored);
        Assert.Null(CostCenter(await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken)));
        Assert.Equal(
            ["Committed", "NoChange", "Committed"],
            lab
                .Audit
                .Observations
                .Where(access => access.Operation == "Patch")
                .Select(access => access.ResourceEffect)
                .ToList());

        return;

        async Task<ScimSourceSyncOutcome> RunFileAsync(
            params string[] records
        )
        {
            // WHY: The test awaits every run before the lab is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var report = await lab.RunAsync(
                definition,
                Snapshot(
                [
                    .. records.Select(record => Raw(1, record)),
                ]),
                ScimSourceSyncMode.Complete,
                cancellationToken);

            return Assert.Single(report.Results)
                .Outcome;
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_TwoRowsWithOneKey_WritesNeitherAndKeepsTheStoredUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot([User(1, "1001", "anna")]), ScimSourceSyncMode.Complete, cancellationToken);
        var before = await ReadAsync(lab, null, cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna.one"), User(2, "1001", "anna.two")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            [(1L, ScimSourceSyncOutcome.DuplicateKey), (2L, ScimSourceSyncOutcome.DuplicateKey)],
            Rows(report));

        Assert.Empty(Removals(report));
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_TwoStoredUsersWithTheKey_ReportsAmbiguousTargetAndKeepsBoth(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await CreateDirectlyAsync(lab, "first", "1001", cancellationToken);
        await CreateDirectlyAsync(lab, "second", "1001", cancellationToken);
        var before = await ReadAsync(lab, null, cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.AmbiguousTarget)], Rows(report));
        Assert.Empty(Removals(report));
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_StoredUserWithoutKey_RemovesItFromACompleteSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var stray = await CreateDirectlyAsync(lab, "stray", null, cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created)], Rows(report));
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deactivated)], Removals(report));
        Assert.Equal(
            stray,
            report.Results.Single(result => result.Position is null)
                .ResourceId);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RowThatIsNoObjectOrFailsItsMapping_ReportsTheRowOnly(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var text = new ScimSourceRow(2, JsonSerializer.SerializeToElement("1002"));
        var wrongType = new ScimSourceRow(
            3,
            JsonSerializer.SerializeToElement(
                new
                {
                    number = "1003",
                    login = 42,
                }));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), text, wrongType]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            [
                (1L, ScimSourceSyncOutcome.Created),
                (2L, ScimSourceSyncOutcome.InvalidRow),
                (3L, ScimSourceSyncOutcome.InvalidRow),
            ],
            Rows(report)
                .OrderBy(row => row.Position));

        Assert.True(report.UserRemovalsWithheld);
        Assert.Single(await ReadAsync(lab, null, cancellationToken));
    }

    /// <summary>Creates a User of the source through the store, as a SCIM client would, with an optional key.</summary>
    private static async Task<string> CreateDirectlyAsync(
        ScimFileLab lab,
        string userName,
        string? externalId,
        CancellationToken cancellationToken
    )
    {
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
            ["userName"] = userName,
        };

        if (externalId is not null)
        {
            body["externalId"] = externalId;
        }

        return await lab.CreateUserAsync(body.ToJsonString(), cancellationToken);
    }
}
