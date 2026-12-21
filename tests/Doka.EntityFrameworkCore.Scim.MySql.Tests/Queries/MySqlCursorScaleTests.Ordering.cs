namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Queries;

public sealed partial class MySqlCursorScaleTests
{
    private static readonly int[] s_groupSizes = [128, 129];
    private static readonly bool[] s_directions = [false, true];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, bool> ShapesAndDirections => new(
        s_shapes
            .SelectMany(shape => s_directions.Select(descending => (shape, descending)))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    // WHY: Only a group beyond 128 ids reads the full id sort after its density probe.
    public static TheoryData<int, bool, bool> DensityProbes => new()
    {
        { 128, false, false },
        { 128, true, false },
        { 129, false, true },
        { 129, true, true },
    };

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<int, bool> GroupSizesAndDirections => new(
        s_groupSizes
            .SelectMany(groupSize => s_directions.Select(descending => (groupSize, descending)))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    [Theory]
    [MemberData(nameof(ShapesAndDirections))]
    public async Task SearchAsync_IdsSharingTheirPrefixPagedForwardAndBack_KeepTheirOrder(
        string shape,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync(shape, cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var collision = inventory.CollidingIds;
        var ordered = descending
            ? collision
                .Reverse()

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : collision;

        var bounded = session.Baseline with
        {
            Count = 1,
            AllowedIds = collision,
            Descending = descending,
        };

        // Act
        var (first, second, back) = await session.PageForwardAndBackAsync(bounded, cancellationToken);

        // Assert
        Assert.Equal(
            [ordered[0], ordered[1], ordered[0]],
            new[] { first, second, back }
                .Select(page => Assert.Single(page.Resources)
                    .Id)
                .ToArray());
    }

    [Theory]
    [MemberData(nameof(GroupSizesAndDirections))]
    public async Task SearchAsync_DeepIdsOfAnAllowedGroupPagedForwardAndBack_KeepTheirOrder(
        int groupSize,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("deep", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var permitted = Permitted(inventory, groupSize);
        var allowed = descending
            ? permitted
                .Reverse()

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : permitted;

        var subset = session.Baseline with
        {
            AllowedIds = permitted,
            Descending = descending,
        };

        // Act
        var (first, last, back) = await session.PageForwardAndBackAsync(subset, cancellationToken);

        // Assert
        Assert.Equal(allowed.Take(100), first.Resources.Select(row => row.Id));
        Assert.Equal(allowed.Skip(100), last.Resources.Select(row => row.Id));
        Assert.Null(last.Next);
        Assert.Equal(allowed.Take(100), back.Resources.Select(row => row.Id));
    }

    [Theory]
    [MemberData(nameof(DensityProbes))]
    public async Task SearchAsync_DeepIdsOfAnAllowedGroup_ProbeTheGroupDensityBeforeTheFullSort(
        int groupSize,
        bool descending,
        bool fullSort
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("deep", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var subset = session.Baseline with
        {
            AllowedIds = Permitted(inventory, groupSize),
            Descending = descending,
        };

        session.Capture.Start();

        // Act
        await session.Service.SearchAsync(subset, cancellationToken);

        // Assert
        session.Capture.AssertDensityProbe(groupSize, fullSort);
    }

    private static string[] Permitted(
        CursorInventory inventory,
        int groupSize
    ) => inventory
        .Sorted
        .Take(groupSize)
        .Select(row => row.Id)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
