namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Value path filters, sorting and patches on multi-valued complex attributes of a custom extension, and search and
/// journal isolation between collections of the same schema.
/// </summary>
public abstract partial class ScimCustomValuePathSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string SchemaId = "urn:example:assignment";

    private const string CoreWithoutHighOther =
        "jobs[team eq \"Core\"] and not (" + SchemaId + ":jobs[team eq \"Other\" and level ge 4])";

    protected ScimCustomValuePathSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines("jobs[regions eq \"East\" and regions eq \"WEST\"]", ScimCustomValuePathValues.Restricted, 0, 1)]
    [DatabaseLines(
        "jobs[regions eq \"East\"] and " + SchemaId + ":jobs[regions eq \"WEST\"]",
        ScimCustomValuePathValues.Restricted,
        0,
        2)]
    [DatabaseLines("jobs[team eq \"Core\" and level ge 4]", ScimCustomValuePathValues.Restricted, 0, 1)]
    [DatabaseLines(
        "jobs[team eq \"Core\"] and " + SchemaId + ":jobs[level ge 4]",
        ScimCustomValuePathValues.Restricted,
        0,
        2)]
    [DatabaseLines(CoreWithoutHighOther, ScimCustomValuePathValues.Restricted, 0, 1)]
    [DatabaseLines("jobs pr", ScimCustomValuePathValues.Restricted, 0, 2)]
    [DatabaseLines("jobs pr", ScimCustomValuePathValues.Current, 0, 3)]
    [DatabaseLines("jobs[not (team eq \"Core\" or level lt 4)]", ScimCustomValuePathValues.Restricted, 0, 1)]
    [DatabaseLines("jobs[not (team eq \"Core\" or level lt 4)]", ScimCustomValuePathValues.Current, 0, 2)]
    [DatabaseLines("jobs[regions eq \"East\" and regions eq \"WEST\"]", ScimCustomValuePathValues.Restricted, 10, 1)]
    [DatabaseLines(
        "jobs[regions eq \"East\"] and " + SchemaId + ":jobs[regions eq \"WEST\"]",
        ScimCustomValuePathValues.Restricted,
        10,
        2)]
    [DatabaseLines("jobs[team eq \"Core\" and level ge 4]", ScimCustomValuePathValues.Restricted, 10, 1)]
    [DatabaseLines(
        "jobs[team eq \"Core\"] and " + SchemaId + ":jobs[level ge 4]",
        ScimCustomValuePathValues.Restricted,
        10,
        2)]
    [DatabaseLines(CoreWithoutHighOther, ScimCustomValuePathValues.Restricted, 10, 1)]
    [DatabaseLines("jobs pr", ScimCustomValuePathValues.Restricted, 10, 2)]
    [DatabaseLines("jobs pr", ScimCustomValuePathValues.Current, 10, 3)]
    [DatabaseLines("jobs[not (team eq \"Core\" or level lt 4)]", ScimCustomValuePathValues.Restricted, 10, 1)]
    [DatabaseLines("jobs[not (team eq \"Core\" or level lt 4)]", ScimCustomValuePathValues.Current, 10, 2)]
    public async Task SearchAsync_JobsValuePathFilter_CountsTheUsersOfTheInventory(
        int databaseLevel,
        int efLevel,
        string expression,
        string scope,
        int size,
        int total
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);

        // Act
        var page = await lab.FindAsync(scope, expression, size);

        // Assert
        Assert.Equal(total, page.TotalResults);
    }

    [Theory]
    [DatabaseLines("jobs[regions eq \"East\" and regions eq \"WEST\"]", "matched")]
    [DatabaseLines("jobs[regions eq \"East\"] and " + SchemaId + ":jobs[regions eq \"WEST\"]", "matched split")]
    [DatabaseLines("jobs[team eq \"Core\" and level ge 4]", "matched")]
    [DatabaseLines("jobs[team eq \"Core\"] and " + SchemaId + ":jobs[level ge 4]", "matched split")]
    [DatabaseLines(CoreWithoutHighOther, "matched")]
    public async Task SearchAsync_JobsValuePathFilterWithAPage_ReturnsTheMatchingUsers(
        int databaseLevel,
        int efLevel,
        string expression,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);

        // Act
        var page = await lab.FindAsync(ScimCustomValuePathValues.Restricted, expression, 10);

        // Assert
        Assert.Equal(
            lab.IdsOf(expected),
            page
                .Resources
                .Select(resource => resource.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines("jobs[team eq \"Core\" and level ge 4]")]
    [DatabaseLines("jobs[team eq \"Core\"] and " + SchemaId + ":jobs[level ge 4]")]
    public async Task SearchAsync_JobsValuePathFilterWithoutAPage_ReturnsNoResources(
        int databaseLevel,
        int efLevel,
        string expression
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);

        // Act
        var page = await lab.FindAsync(ScimCustomValuePathValues.Restricted, expression, 0);

        // Assert
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(10)]
    public async Task SearchAsync_CombinedConditionsOnOneJob_CountThroughTheValueRowsOfTheSameJob(
        int databaseLevel,
        int efLevel,
        int size
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        lab.Observer.Reads.Clear();

        // Act
        await lab.FindAsync(ScimCustomValuePathValues.Restricted, "jobs[team eq \"Core\" and level ge 4]", size);

        // Assert
        var countSql = Assert.Single(
            lab.Observer.Reads,
            sql => sql.StartsWith("SELECT COUNT(", StringComparison.OrdinalIgnoreCase)
                || sql.StartsWith("SELECT COUNT_BIG(", StringComparison.OrdinalIgnoreCase));

        Assert.Contains("ParentNumber", countSql, StringComparison.Ordinal);
        Assert.Contains("ScalarMatchKey", countSql, StringComparison.Ordinal);
        Assert.Contains("ScalarSortKey", countSql, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MatchingJobWithAnUnreadableCode_ReturnsTheJobWithoutTheCode(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);

        // Act
        var page = await lab.FindAsync(
            ScimCustomValuePathValues.Restricted,
            "jobs[team eq \"Core\" and level ge 4]",
            10);

        // Assert
        var value = JobsLab
            .Jobs(
                Assert.Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                    .Resource)[0];

        Assert.False(value.TryGetProperty("internalCode", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NegatedJobCondition_ReturnsTheUserWithTheOtherHighJob(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);

        // Act
        var page = await lab.FindAsync(
            ScimCustomValuePathValues.Restricted,
            "jobs[not (team eq \"Core\" or level lt 4)]",
            10);

        // Assert
        Assert.Equal(
            "split",
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(10)]
    public async Task SearchAsync_RegionsFilterWithoutReadingRegions_Returns403(
        int databaseLevel,
        int efLevel,
        int size
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            "hidden-regions",
            "jobs[regions eq \"East\" and regions eq \"WEST\"]",
            size));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("jobs[internalCode eq \"private\"]", 0)]
    [DatabaseLines("jobs[internalCode eq \"private\"]", 10)]
    [DatabaseLines("jobs[team pr or not (internalCode pr)]", 0)]
    [DatabaseLines("jobs[team pr or not (internalCode pr)]", 10)]
    public async Task SearchAsync_FilterOnAnUnreadableJobCode_Returns403(
        int databaseLevel,
        int efLevel,
        string expression,
        int size
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            ScimCustomValuePathValues.Restricted,
            expression,
            size));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RootJobsFilterOverUsersAndGroups_FindsTheMatchedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        var request = JobsLab.Request(
            ScimCustomValuePathValues.JobsLab.RestrictedScope,
            JobsLab.Parse(SchemaId + ":jobs[department pr or (team eq \"Core\" and level ge 4)]"),
            10);

        // Act
        var page = await lab.Search.SearchAsync(
            [request, request with { ResourceType = ScimIdentityResourceTypes.Group }],
            cancellationToken);

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Equal(
            lab.Ids["matched"],
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_JobsFilterNamingAnUndeclaredSubAttributeForUsersOnly_Returns400InvalidFilter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        var request = JobsLab.Request(
            ScimCustomValuePathValues.JobsLab.RestrictedScope,
            JobsLab.Parse(SchemaId + ":jobs[department pr or (team eq \"Core\" and level ge 4)]"),
            10);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Search.SearchAsync(request, cancellationToken));

        // Assert
        Assert.Equal(
            "invalidFilter",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RootFilterOnAnUnreadableJobCode_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        var denied = JobsLab.Request(
            ScimCustomValuePathValues.JobsLab.RestrictedScope,
            JobsLab.Parse(SchemaId + ":jobs[department pr or internalCode pr]"),
            10);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Search.SearchAsync(
            [denied, denied with { ResourceType = ScimIdentityResourceTypes.Group }],
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }
}
