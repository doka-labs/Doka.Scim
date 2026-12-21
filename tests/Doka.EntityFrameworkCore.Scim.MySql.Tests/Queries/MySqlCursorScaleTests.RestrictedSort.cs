namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Queries;

/// <summary>
/// Sorts the inventory by emails.value while emails.type is not readable. Every resource carries the attribute
/// rows of the first one, so the sort meets a full attribute table.
/// </summary>
public sealed partial class MySqlCursorScaleTests
{
    [Fact]
    public async Task SearchAsync_RestrictedSortCountOnly_CountsTheWholeInventoryWithoutResources()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("restricted", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);

        // Act
        var page = await session.Service.SearchAsync(RestrictedCount(session, null), cancellationToken);

        // Assert
        Assert.Equal(MySqlCursorInventories.Size, page.TotalResults);
        Assert.Empty(page.Resources);
    }

    [Fact]
    public async Task SearchAsync_RestrictedSortWithASelectiveName_CountsAndReturnsTheOneMatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("restricted", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var request = RestrictedCount(session, SeedNameFilter(inventory));

        // Act
        var page = await session.Service.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Equal(
            inventory.Sorted[0].Id,
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task SearchAsync_RestrictedSort_CountsWithoutReadingAttributeValues(
        bool selective,
        int plans
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("restricted", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var request = RestrictedCount(
            session,
            selective
                ? SeedNameFilter(inventory)
                : null);

        session.Capture.Start();

        // Act
        await session.Service.SearchAsync(request, cancellationToken);

        // Assert
        var evidence = await session.Capture.ReadRestrictedPlansAsync(session.Analysis, cancellationToken);
        Assert.False(evidence.CountReadsAttributeValues);
        Assert.Equal(plans, evidence.Plans);
    }

    [Fact]
    public async Task SearchAsync_RestrictedSortWithASelectiveName_PlansEveryStatementThroughTheScopedNameIndex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("restricted", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var request = RestrictedCount(session, SeedNameFilter(inventory));
        session.Capture.Start();

        // Act
        await session.Service.SearchAsync(request, cancellationToken);

        // Assert
        var evidence = await session.Capture.ReadRestrictedPlansAsync(session.Analysis, cancellationToken);
        Assert.Equal(evidence.Plans, evidence.ScopedNamePlans);
    }

    [Fact]
    public async Task SearchAsync_RestrictedSortFirstPage_StartsWithTheSeedAndContinues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("restricted", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);

        // Act
        var first = await session.Service.SearchAsync(
            RestrictedSort(session) with
            {
                Count = 1,
                IncludeTotal = false,
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            inventory.Sorted[0].Id,
            Assert.Single(first.Resources)
                .Id);

        Assert.NotNull(first.Next);
    }

    [Fact]
    public async Task SearchAsync_RestrictedSortAtOffset18000_ReturnsTheResourceThereWithBothPositions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("restricted", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);

        // Act
        var deep = await session.Service.SearchAsync(
            RestrictedSort(session) with
            {
                StartIndex = 18_001,
                Count = 1,
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            inventory.Sorted[18_000].Id,
            Assert.Single(deep.Resources)
                .Id);

        Assert.Equal(MySqlCursorInventories.Size, deep.TotalResults);
        Assert.NotNull(deep.Next);
        Assert.NotNull(deep.Previous);
    }

    private static ScimIdentitySearchRequest RestrictedSort(
        CursorSession session
    ) => session.Baseline with
    {
        SortBy = "emails.value",
        CanReadField = (_, path) => path != "emails.type",
        Count = 0,
        IncludeTotal = true,
    };

    private static ScimIdentitySearchRequest RestrictedCount(
        CursorSession session,
        ScimFilter? filter
    ) => RestrictedSort(session) with
    {
        Count = filter is null
            ? 0
            : 1,
        Filter = filter,
    };

    private static ScimFilter SeedNameFilter(
        CursorInventory inventory
    ) => ScimFilterParser.TryParse($"userName eq \"{inventory.Sorted[0].Name}\"", out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The name filter of the seed does not parse.");
}
