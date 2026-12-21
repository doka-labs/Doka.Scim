namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Queries;

/// <summary>
/// Pages through inventories of 20,000 users with uuid, opaque and deep ids and compares every page with the
/// inventory sorted in memory. The plan cases check on MariaDB that the pages read through the expected indexes.
/// </summary>
public sealed partial class MySqlCursorScaleTests : IClassFixture<MySqlCursorInventories>
{
    private static readonly string[] s_shapes = ["uuid", "opaque", "deep"];
    private static readonly int[] s_positions = [0, 18_000];
    private static readonly bool[] s_selectivity = [false, true];

    // WHY: A selective name filter reads two rows through the scoped name index; an unfiltered page reads one page
    // plus one through the inventory index, and the deep ids scan the primary key at most once.
    private static readonly (string Shape, bool Selective, int Reads, string Index, int Bound, int Passes)[]
        s_keysetPlans =
        [
            ("uuid", false, 102, "IX_Scale_ScimResources_InventoryDigest_IdOrderPrefix", 500, int.MaxValue),
            ("opaque", false, 102, "IX_Scale_ScimResources_InventoryDigest_IdOrderPrefix", 15_000, int.MaxValue),
            ("deep", false, 102, "PRIMARY", 15_000, 1),
            ("uuid", true, 2, "IX_Scale_ScimUsers_ScopedNameKey", 5, int.MaxValue),
            ("opaque", true, 2, "IX_Scale_ScimUsers_ScopedNameKey", 5, int.MaxValue),
            ("deep", true, 2, "IX_Scale_ScimUsers_ScopedNameKey", 5, int.MaxValue),
        ];

    private readonly MySqlCursorInventories _inventories;

    public MySqlCursorScaleTests(
        MySqlCursorInventories inventories
    )
    {
        _inventories = inventories;
    }

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, int, bool, int, string, int, int> KeysetPlanPages => new(
        s_keysetPlans
            .SelectMany(plan => s_positions.Select(position
                => (plan.Shape, position, plan.Selective, plan.Reads, plan.Index, plan.Bound, plan.Passes)))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, int, bool> KeysetPages => new(
        s_shapes
            .SelectMany(shape
                => s_positions.SelectMany(position => s_selectivity.Select(selective => (shape, position, selective))))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    [Theory]
    [InlineData("uuid")]
    [InlineData("opaque")]
    [InlineData("deep")]
    public async Task SearchAsync_AfterAnExplicitPosition_ReturnsTheFollowingInventoryPage(
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync(shape, cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var preceding = inventory.Sorted[18_000 - session.Baseline.Count - 1].Sort;

        // Act
        var prior = await session.Service.SearchAsync(
            session.Baseline with { After = new ScimSearchPosition(preceding, preceding) },
            cancellationToken);

        // Assert
        Assert.Equal(
            inventory
                .Sorted
                .Skip(18_000 - session.Baseline.Count)
                .Take(session.Baseline.Count)
                .Select(row => row.Id),
            prior.Resources.Select(row => row.Id));
    }

    [Theory]
    [MemberData(nameof(KeysetPages))]
    public async Task SearchAsync_KeysetPage_MatchesTheIndependentInventory(
        string shape,
        int position,
        bool selective
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync(shape, cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var wanted = Wanted(inventory, position, selective);
        var request = await KeysetRequestAsync(inventory, session, position, selective, cancellationToken);

        // Act
        var page = await session.Service.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Equal(wanted.Select(row => row.Id), page.Resources.Select(row => row.Id));
    }

    [Theory]
    [MemberData(nameof(KeysetPages))]
    public async Task SearchAsync_KeysetPage_ReturnsOneSnapshotPerResource(
        string shape,
        int position,
        bool selective
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync(shape, cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var wanted = Wanted(inventory, position, selective);
        var request = await KeysetRequestAsync(inventory, session, position, selective, cancellationToken);

        // Act
        var page = await session.Service.SearchAsync(request, cancellationToken);

        // Assert
        Assert.NotNull(page.Snapshots);
        Assert.Equal(wanted.Length, page.Snapshots.Count);
    }

    [Theory]
    [MemberData(nameof(KeysetPlanPages))]
    public async Task SearchAsync_KeysetPage_ReadsThroughTheExpectedIndexWithBoundedRows(
        string shape,
        int position,
        bool selective,
        int reads,
        string index,
        int rowBound,
        int inventoryPasses
    )
    {
        // Arrange
        Assert.SkipUnless(
            MySqlServer.IsMariaDb,
            "The plan evidence needs ANALYZE FORMAT=JSON, which only MariaDB has.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync(shape, cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var request = await KeysetRequestAsync(inventory, session, position, selective, cancellationToken);
        session.Capture.Start();

        // Act
        await session.Service.SearchAsync(request, cancellationToken);

        // Assert
        await session.Capture.AssertKeysetPlansAsync(
            session.Analysis,
            new KeysetPlan(reads, index, rowBound, inventoryPasses),
            cancellationToken);
    }

    private static (string Id, string Name, string Sort)[] Wanted(
        CursorInventory inventory,
        int position,
        bool selective
    ) => selective
        ? inventory
            .Sorted
            .Skip(position + 25)
            .Take(1)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : inventory
            .Sorted
            .Skip(position)
            .Take(100)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

    /// <summary>
    /// Builds the request of a keyset page at the position: after the next position of the page before it, and for
    /// a selective page filtered on the upper-case name of the 26th row from there.
    /// </summary>
    private static async Task<ScimIdentitySearchRequest> KeysetRequestAsync(
        CursorInventory inventory,
        CursorSession session,
        int position,
        bool selective,
        CancellationToken cancellationToken
    )
    {
        ScimSearchPosition? anchor = null;
        if (position != 0)
        {
            var preceding = inventory.Sorted[position - session.Baseline.Count - 1].Sort;
            var prior = await session.Service.SearchAsync(
                session.Baseline with { After = new ScimSearchPosition(preceding, preceding) },
                cancellationToken);

            anchor = prior.Next
                ?? throw new InvalidOperationException("The page before the position has no next position.");
        }

        ScimFilter? filter = null;
        if (selective
            && !ScimFilterParser.TryParse(
                $"userName eq \"{Wanted(inventory, position, true)[0].Name.ToUpperInvariant()}\"",
                out filter,
                out _))
        {
            throw new InvalidOperationException("The name filter of the selective page does not parse.");
        }

        return session.Baseline with
        {
            After = anchor,
            Filter = filter,
        };
    }
}
