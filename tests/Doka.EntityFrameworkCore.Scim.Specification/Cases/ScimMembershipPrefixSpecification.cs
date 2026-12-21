using Doka.Graph;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Membership graph tables of two table prefixes in one database of the test application's engine.</summary>
public abstract class ScimMembershipPrefixSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimMembershipPrefixSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateTablesAsync_TwoPrefixesInOneDatabase_ShareTheInventoryDigest(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var lab = await ScimMembershipPrefixLab.StartAsync(
            database.UseScimConnection(new DbContextOptionsBuilder(), connection),
            cancellationToken);

        // Act
        var inventories = (lab.First.Inventory, lab.Second.Inventory);

        // Assert
        Assert.Equal(inventories.Item1, inventories.Item2);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateTablesAsync_TwoPrefixesInOneDatabase_StoreDistinctMemberKeys(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var lab = await ScimMembershipPrefixLab.StartAsync(
            database.UseScimConnection(new DbContextOptionsBuilder(), connection),
            cancellationToken);

        // Act
        var members = (lab.First.Member, lab.Second.Member);

        // Assert
        Assert.NotEqual(members.Item1, members.Item2);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReachableTo_MemberOfItsOwnPrefix_ReachesOnlyItsGroup(
        int databaseLevel,
        int efLevel,
        bool second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var lab = await ScimMembershipPrefixLab.StartAsync(
            database.UseScimConnection(new DbContextOptionsBuilder(), connection),
            cancellationToken);

        var store = new Dictionary<bool, ScimMembershipPrefixLab.PrefixedStore>
        {
            [false] = lab.First,
            [true] = lab.Second,
        }[second];

        // Act
        var parents = await lab.ReadParentsAsync(store, store.Member);

        // Assert
        Assert.Equal([store.Group], parents);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReachableTo_MemberOfTheOtherPrefix_ThrowsANodeReferenceError(
        int databaseLevel,
        int efLevel,
        bool second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var lab = await ScimMembershipPrefixLab.StartAsync(
            database.UseScimConnection(new DbContextOptionsBuilder(), connection),
            cancellationToken);

        var stores = new Dictionary<bool, ScimMembershipPrefixLab.PrefixedStore>
        {
            [false] = lab.First,
            [true] = lab.Second,
        };

        var store = stores[second];
        var other = stores[!second];

        // Act
        var error = await Record.ExceptionAsync(() => lab.ReadParentsAsync(store, other.Member));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(error)
                .Role);
    }
}
