namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManagerDisplayGrantSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_EmployeeManagedThroughAReference_ShowsTheGrantedManagerDisplay(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var second = lab
            .IdsOf("second")
            .Single();

        // Act
        var page = await lab.Search.SearchAsync(lab.Versioned, cancellationToken);

        // Assert
        var employee = Assert.Single(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false),
            entry => DisplayLab.IdOf(entry) == second);

        Assert.Equal(
            DisplayLab.ZuluDisplay,
            employee
                .Resource
                .GetProperty(ScimManagerDisplayGrantValues.DisplayLab.Enterprise)
                .GetProperty("manager")
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines("alpha zulu", "eq", "second")]
    [DatabaseLines("alpha zulu", "ne", "first private missing")]
    [DatabaseLines("alpha", "eq", "")]
    [DatabaseLines("alpha", "ne", "first second private missing")]
    public async Task SearchAsync_VersionOfTheFullyGrantedView_MatchesOnlyUnderTheSameGrants(
        int databaseLevel,
        int efLevel,
        string grants,
        string op,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var tag = (await lab.VersionsAsync("alpha zulu", cancellationToken))[lab
            .IdsOf("second")
            .Single()];

        var probe = lab.Versioned with
        {
            Filter = DisplayLab.Parse("meta.version " + op + " " + JsonSerializer.Serialize(tag)),
            ManagerDisplayTargets = lab.Grants(grants),
        };

        // Act
        var result = await lab.Search.SearchAsync(probe, cancellationToken);

        // Assert
        var ids = lab
            .IdsOf(expected)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ids,
            result
                .Resources
                .Select(item => item.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.Equal(ids.Length, result.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VersionEqualityUnderTheSameGrants_ReturnsTheSnapshotWithThatVersion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var tag = (await lab.VersionsAsync("alpha zulu", cancellationToken))[lab
            .IdsOf("second")
            .Single()];

        var probe = lab.Versioned with
        {
            Filter = DisplayLab.Parse("meta.version eq " + JsonSerializer.Serialize(tag)),
        };

        // Act
        var result = await lab.Search.SearchAsync(probe, cancellationToken);

        // Assert
        Assert.Equal(
            tag,
            DisplayLab.VersionOf(
                Assert.Single(
                    Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(result.Snapshots, exactMatch: false))));
    }

    [Theory]
    [DatabaseLines("alpha zulu", true)]
    [DatabaseLines("alpha", false)]
    public async Task SearchAsync_VersionOfAnEmployee_DependsOnTheGrantedManagerDisplay(
        int databaseLevel,
        int efLevel,
        string grants,
        bool sameVersion
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var second = lab
            .IdsOf("second")
            .Single();

        var tag = (await lab.VersionsAsync("alpha zulu", cancellationToken))[second];

        // Act
        var versions = await lab.VersionsAsync(grants, cancellationToken);

        // Assert
        Assert.Equal(sameVersion, string.Equals(tag, versions[second], StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines("alpha zulu", "sw")]
    [DatabaseLines("alpha zulu", "co")]
    [DatabaseLines("alpha zulu", "ew")]
    [DatabaseLines("alpha zulu", "gt")]
    [DatabaseLines("alpha zulu", "ge")]
    [DatabaseLines("alpha zulu", "lt")]
    [DatabaseLines("alpha zulu", "le")]
    [DatabaseLines("alpha", "sw")]
    [DatabaseLines("alpha", "co")]
    [DatabaseLines("alpha", "ew")]
    [DatabaseLines("alpha", "gt")]
    [DatabaseLines("alpha", "ge")]
    [DatabaseLines("alpha", "lt")]
    [DatabaseLines("alpha", "le")]
    public async Task SearchAsync_VersionComparison_SelectsWhatTheFilterEvaluatorSelects(
        int databaseLevel,
        int efLevel,
        string grants,
        string op
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var tag = (await lab.VersionsAsync("alpha zulu", cancellationToken))[lab
            .IdsOf("second")
            .Single()];

        var view = lab.Versioned with { ManagerDisplayTargets = lab.Grants(grants) };
        var snapshots = Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(
            (await lab.Search.SearchAsync(view, cancellationToken)).Snapshots,
            exactMatch: false);

        var filter = DisplayLab.Parse(
            "meta.version "
            + op
            + " "
            + JsonSerializer.Serialize(
                ScimManagerDisplayGrantValues
                    .VersionArguments[op](tag)));

        // Act
        var result = await lab.Search.SearchAsync(view with { Filter = filter }, cancellationToken);

        // Assert
        var predicate = new ScimFilterEvaluator().Bind(filter, ScimIdentityResourceTypes.User);
        var expected = snapshots
            .Where(item => predicate(item.Resource))
            .Select(DisplayLab.IdOf)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            expected,
            result
                .Resources
                .Select(item => item.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.Equal(expected.Length, result.TotalResults);
    }

    [Theory]
    [DatabaseLines("alpha zulu", false)]
    [DatabaseLines("alpha zulu", true)]
    [DatabaseLines("alpha", false)]
    [DatabaseLines("alpha", true)]
    public async Task SearchAsync_FirstPageSortedByVersion_ReturnsTheFirstTwoInSortKeyOrder(
        int databaseLevel,
        int efLevel,
        string grants,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var expected = DisplayLab.VersionOrder(await lab.VersionsAsync(grants, cancellationToken), descending);

        // Act
        var page = await lab.Search.SearchAsync(VersionQuery(lab, grants, descending), cancellationToken);

        // Assert
        Assert.Equal(expected.Length, page.TotalResults);
        Assert.Equal(
            expected[..2],
            page
                .Resources
                .Select(item => item.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines("alpha zulu", false)]
    [DatabaseLines("alpha zulu", true)]
    [DatabaseLines("alpha", false)]
    [DatabaseLines("alpha", true)]
    public async Task SearchAsync_SecondPageSortedByVersion_ReturnsTheLastTwoWithoutANextPage(
        int databaseLevel,
        int efLevel,
        string grants,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var expected = DisplayLab.VersionOrder(await lab.VersionsAsync(grants, cancellationToken), descending);
        var query = VersionQuery(lab, grants, descending);
        var firstPage = await lab.Search.SearchAsync(query, cancellationToken);

        // Act
        var secondPage = await lab.Search.SearchAsync(query with { After = firstPage.Next }, cancellationToken);

        // Assert
        Assert.Equal(
            expected[2..],
            secondPage
                .Resources
                .Select(item => item.Id)
                .ToArray());

        Assert.Null(secondPage.Next);
    }

    [Theory]
    [DatabaseLines("alpha zulu", false)]
    [DatabaseLines("alpha zulu", true)]
    [DatabaseLines("alpha", false)]
    [DatabaseLines("alpha", true)]
    public async Task SearchAsync_BackwardFromTheSecondPageByVersion_ReturnsTheFirstPage(
        int databaseLevel,
        int efLevel,
        string grants,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var expected = DisplayLab.VersionOrder(await lab.VersionsAsync(grants, cancellationToken), descending);
        var query = VersionQuery(lab, grants, descending);
        var firstPage = await lab.Search.SearchAsync(query, cancellationToken);
        var secondPage = await lab.Search.SearchAsync(query with { After = firstPage.Next }, cancellationToken);

        // Act
        var backward = await lab.Search.SearchAsync(
            query with
            {
                After = secondPage.Previous,
                Backward = true,
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            expected[..2],
            backward
                .Resources
                .Select(item => item.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByVersion_OrdersInTheDatabase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        lab.Observer.Reads.Clear();

        // Act
        await lab.Search.SearchAsync(VersionQuery(lab, "alpha zulu", false), cancellationToken);

        // Assert
        Assert.Contains(lab.Observer.Reads, sql => sql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase));
    }

    private static ScimIdentitySearchRequest VersionQuery(
        DisplayLab lab,
        string grants,
        bool descending
    ) => lab.Versioned with
    {
        ManagerDisplayTargets = lab.Grants(grants),
        SortBy = "meta.version",
        Descending = descending,
        Count = 2,
    };
}
