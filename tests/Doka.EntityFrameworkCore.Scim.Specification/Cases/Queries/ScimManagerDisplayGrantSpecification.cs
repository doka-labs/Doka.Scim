namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Filtering, sorting and version tags of users whose manager display depends on the managers the caller may read.
/// </summary>
public abstract partial class ScimManagerDisplayGrantSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimManagerDisplayGrantSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines("alpha zulu", 2)]
    [DatabaseLines("alpha", 1)]
    [DatabaseLines("", 0)]
    public async Task SearchAsync_PresentManagerDisplayWithoutAPage_CountsOnlyGrantedManagers(
        int databaseLevel,
        int efLevel,
        string grants,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var request = lab.Request with
        {
            SortBy = null,
            Filter = DisplayLab.Assigned(),
            Count = 0,
            ManagerDisplayTargets = lab.Grants(grants),
        };

        // Act
        var count = await lab.Search.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Empty(count.Resources);
        Assert.Equal(expected, count.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_PresentManagerDisplayWithoutAPage_CountsInTheDatabase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var request = lab.Request with
        {
            SortBy = null,
            Filter = DisplayLab.Assigned(),
            Count = 0,
        };

        lab.Observer.Reads.Clear();

        // Act
        await lab.Search.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Contains(lab.Observer.Reads, sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_FirstPageSortedByManagerDisplay_ReturnsTheFirstTwoInDisplayOrder(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var expected = lab
            .DisplayOrder()[descending];

        // Act
        var page = await lab.Search.SearchAsync(lab.Request with { Descending = descending }, cancellationToken);

        // Assert
        Assert.Equal(4, page.TotalResults);
        Assert.Equal(
            expected[..2],
            page
                .Resources
                .Select(item => item.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SecondPageSortedByManagerDisplay_ReturnsTheLastTwoWithoutANextPage(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var expected = lab
            .DisplayOrder()[descending];

        var start = lab.Request with { Descending = descending };
        var page = await lab.Search.SearchAsync(start, cancellationToken);

        // Act
        var next = await lab.Search.SearchAsync(start with { After = page.Next }, cancellationToken);

        // Assert
        Assert.Equal(
            expected[2..],
            next
                .Resources
                .Select(item => item.Id)
                .ToArray());

        Assert.Null(next.Next);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_BackwardFromTheSecondPageByManagerDisplay_ReturnsTheFirstPage(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var expected = lab
            .DisplayOrder()[descending];

        var start = lab.Request with { Descending = descending };
        var page = await lab.Search.SearchAsync(start, cancellationToken);
        var next = await lab.Search.SearchAsync(start with { After = page.Next }, cancellationToken);

        // Act
        var prior = await lab.Search.SearchAsync(
            start with
            {
                After = next.Previous,
                Backward = true,
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            expected[..2],
            prior
                .Resources
                .Select(item => item.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByManagerDisplay_OrdersByTheStoredDisplaySortKey(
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
        await lab.Search.SearchAsync(lab.Request, cancellationToken);

        // Assert
        Assert.Contains(
            lab.Observer.Reads,
            sql => sql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("DisplaySort", StringComparison.Ordinal));
    }
}
