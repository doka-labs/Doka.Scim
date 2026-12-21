namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstPageByDisplayName_ReturnsTheFirstTwoUsersWithACursor(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var first = await lab.FindAsync(SearchLab.Request);

        // Assert
        Assert.Equal(4, first.TotalResults);
        Assert.Equal(
            lab.Ids("bob carol"),
            first
                .Resources
                .Select(row => row.Id)
                .ToArray());

        Assert.NotNull(first.Next);
        Assert.Equal(
            first.Resources.Count,
            Assert.IsType<IReadOnlyList<ScimSearchPosition>>(first.Positions, exactMatch: false)
                .Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstPageByDisplayName_CountsAndLimitsInTheDatabase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        lab.Observer.Reads.Clear();

        // Act
        await lab.FindAsync(SearchLab.Request);

        // Assert
        Assert.Contains(lab.Observer.Reads, text => text.Contains("COUNT", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            lab.Observer.Reads,
            text => text.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)
                && (text.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("FETCH NEXT", StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_PageOfOne_ExecutesAsManyStatementsAsAPageOfTwo(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        lab.Observer.Reads.Clear();
        await lab.FindAsync(SearchLab.Request);
        var statementsForTwo = lab.Observer.Reads.Count;
        lab.Observer.Reads.Clear();

        // Act
        await lab.FindAsync(SearchLab.Request with { Count = 1 });

        // Assert
        Assert.Equal(statementsForTwo, lab.Observer.Reads.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ReaderWithoutTheExtensionSchema_OmitsTheExtension(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var first = await lab.FindAsync(SearchLab.Request);

        // Assert
        Assert.False(
            Assert
                .IsType<IReadOnlyList<ScimResourceSnapshot>>(first.Snapshots, exactMatch: false)[0]
                .Resource
                .TryGetProperty(ScimSearchCaseValues.Enterprise, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ReaderOfTheExtensionWithPrivateFields_ReturnsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var authorized = await lab.FindAsync(
            SearchLab.Request with
            {
                CanReadSchema = _ => true,
                CanReadField = (_, path) => path is not ("name.givenName" or "organization"),
            });

        // Assert
        var bob = Assert
            .IsType<IReadOnlyList<ScimResourceSnapshot>>(authorized.Snapshots, exactMatch: false)[0].Resource;

        Assert.Equal(
            "1234",
            bob
                .GetProperty(ScimSearchCaseValues.Enterprise)
                .GetProperty("employeeNumber")
                .GetString());

        Assert.False(
            bob
                .GetProperty(ScimSearchCaseValues.Enterprise)
                .TryGetProperty("organization", out _));

        Assert.Equal(
            "Test",
            bob
                .GetProperty("name")
                .GetProperty("familyName")
                .GetString());

        Assert.False(
            bob
                .GetProperty("name")
                .TryGetProperty("givenName", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnAReadableExtensionField_FindsBob(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(
            SearchLab.Request with
            {
                CanReadSchema = _ => true,
                Filter = Parse(ScimSearchCaseValues.Enterprise + ":employeeNumber eq \"1234\""),
            });

        // Assert
        Assert.Equal(
            lab.Id("bob"),
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnAnUnreadableSchema_Returns403WithoutAnyRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        lab.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            SearchLab.Request with { Filter = Parse(EmployeeNumberPresent) }));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Empty(lab.Observer.Reads);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_PageAfterTheFirst_ReturnsTheLastTwoUsersAsTheLastPage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var first = await lab.FindAsync(SearchLab.Request);

        // Act
        var following = await lab.FindAsync(SearchLab.Request with { After = first.Next });

        // Assert
        Assert.Equal(
            lab.Ids("alice dan"),
            following
                .Resources
                .Select(row => row.Id)
                .ToArray());

        Assert.Null(following.Next);
        Assert.NotNull(following.Previous);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_BackwardFromTheSecondPage_ReturnsTheFirstPageWithoutAPrevious(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var first = await lab.FindAsync(SearchLab.Request);
        var following = await lab.FindAsync(SearchLab.Request with { After = first.Next });

        // Act
        var previous = await lab.FindAsync(
            SearchLab.Request with
            {
                After = following.Previous,
                Backward = true,
            });

        // Assert
        Assert.Equal(
            first
                .Resources
                .Select(row => row.Id)
                .ToArray(),
            previous
                .Resources
                .Select(row => row.Id)
                .ToArray());

        Assert.Null(previous.Previous);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstLivePageOfOne_ReturnsBob(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var firstLive = await lab.FindAsync(Live());

        // Assert
        Assert.Equal(
            lab.Id("bob"),
            Assert.Single(firstLive.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondLivePageOfOne_ReturnsCarolWithAPrevious(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var firstLive = await lab.FindAsync(Live());

        // Act
        var secondLive = await lab.FindAsync(Live() with { After = firstLive.Next });

        // Assert
        Assert.Equal(
            lab.Id("carol"),
            Assert.Single(secondLive.Resources)
                .Id);

        Assert.NotNull(secondLive.Previous);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_LivePageNarrowedToAllowedIds_ReturnsCarolWithoutAPrevious(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var firstLive = await lab.FindAsync(Live());

        // Act
        var narrowed = await lab.FindAsync(
            Live() with
            {
                After = firstLive.Next,
                AllowedIds = lab.Ids("carol alice"),
            });

        // Assert
        Assert.Equal(
            lab.Id("carol"),
            Assert.Single(narrowed.Resources)
                .Id);

        Assert.Null(narrowed.Previous);
        Assert.NotNull(narrowed.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_BackwardLivePageNarrowedToBob_ReturnsBobWithoutNeighbors(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var firstLive = await lab.FindAsync(Live());
        var secondLive = await lab.FindAsync(Live() with { After = firstLive.Next });

        // Act
        var narrowedBack = await lab.FindAsync(
            Live() with
            {
                After = secondLive.Previous,
                Backward = true,
                AllowedIds = lab.Ids("bob"),
            });

        // Assert
        Assert.Equal(
            lab.Id("bob"),
            Assert.Single(narrowedBack.Resources)
                .Id);

        Assert.Null(narrowedBack.Next);
        Assert.Null(narrowedBack.Previous);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_StartIndexBeyondTheEndWithoutATotal_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var exhausted = await lab.FindAsync(
            SearchLab.Request with
            {
                StartIndex = long.MaxValue,
                IncludeTotal = false,
            });

        // Assert
        Assert.Empty(exhausted.Resources);
        Assert.Null(exhausted.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_DescendingDisplayName_ReturnsDanAndAliceFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var down = await lab.FindAsync(SearchLab.Request with { Descending = true });

        // Assert
        Assert.Equal(
            lab.Ids("dan alice"),
            down
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondDescendingPage_ReturnsCarolAndBob(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var down = await lab.FindAsync(SearchLab.Request with { Descending = true });

        // Act
        var downMore = await lab.FindAsync(
            SearchLab.Request with
            {
                Descending = true,
                After = down.Next,
            });

        // Assert
        Assert.Equal(
            lab.Ids("carol bob"),
            downMore
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_BackwardFromTheSecondDescendingPage_ReturnsTheFirstDescendingPage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var down = await lab.FindAsync(SearchLab.Request with { Descending = true });
        var downMore = await lab.FindAsync(
            SearchLab.Request with
            {
                Descending = true,
                After = down.Next,
            });

        // Act
        var upAgain = await lab.FindAsync(
            SearchLab.Request with
            {
                Descending = true,
                After = downMore.Previous,
                Backward = true,
            });

        // Assert
        Assert.Equal(
            down
                .Resources
                .Select(row => row.Id)
                .ToArray(),
            upAgain
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    /// <summary>Gets pages of one user without a total.</summary>
    private static ScimIdentitySearchRequest Live() => SearchLab.Request with
    {
        Count = 1,
        IncludeTotal = false,
    };
}
