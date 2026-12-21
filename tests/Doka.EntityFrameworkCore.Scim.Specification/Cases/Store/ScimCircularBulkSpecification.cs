using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Bulk cycles of groups that reference each other: rejection without a trace and mutual creation.</summary>
public abstract class ScimCircularBulkSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimCircularBulkSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateCycleAsync_TypeWhoseEndpointChangesInsideTheCycle_Rejects503AtTheSecondEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = CycleStore(scope);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateCycleAsync(
            ScimCircularBulkValues.RejectedCycles[ScimCircularBulkValues.MovedEndpoint],
            cancellationToken));

        // Assert
        var changed = Assert.IsType<ScimBulkCycleException>(error);
        Assert.Equal(1, changed.Index);
        Assert.Equal(503, changed.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateCycleAsync_PeerThatReferencesAGroupAsAUser_Rejects400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = CycleStore(scope);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateCycleAsync(
            ScimCircularBulkValues.RejectedCycles[ScimCircularBulkValues.WrongMemberType],
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimBulkCycleException>(error);
        Assert.Equal(400, rejected.Status);
    }

    [Theory]
    [DatabaseLines(ScimCircularBulkValues.MovedEndpoint)]
    [DatabaseLines(ScimCircularBulkValues.WrongMemberType)]
    public async Task CreateCycleAsync_RejectedCycle_LeavesNoReservationMembershipJournalEntryOrInventory(
        int databaseLevel,
        int efLevel,
        string cycle
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var before = await CountRowsAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var store = CycleStore(scope);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateCycleAsync(
            ScimCircularBulkValues.RejectedCycles[cycle],
            cancellationToken));

        // Assert
        Assert.IsType<ScimBulkCycleException>(error);
        Assert.Equal(before, await CountRowsAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateCycleAsync_MutualGroups_CreatesEachGroupWithTheOtherAsMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = CycleStore(scope);

        // Act
        await store.CreateCycleAsync(
            [
                ScimCircularBulkValues.Peer(ScimCircularBulkValues.First, ScimCircularBulkValues.Second, "Group"),
                ScimCircularBulkValues.Peer(ScimCircularBulkValues.Second, ScimCircularBulkValues.First, "Group"),
            ],
            cancellationToken);

        // Assert
        var resources = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        Assert.Equal(
            ScimCircularBulkValues.Second,
            await FirstMemberAsync(resources, ScimCircularBulkValues.First, cancellationToken));

        Assert.Equal(
            ScimCircularBulkValues.First,
            await FirstMemberAsync(resources, ScimCircularBulkValues.Second, cancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimCircularBulkValues.First)]
    [DatabaseLines(ScimCircularBulkValues.Second)]
    public async Task GetAsync_CycleGroupFromAnotherSource_ReturnsNull(
        int databaseLevel,
        int efLevel,
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        await CycleStore(scope)
            .CreateCycleAsync(
                [
                    ScimCircularBulkValues.Peer(ScimCircularBulkValues.First, ScimCircularBulkValues.Second, "Group"),
                    ScimCircularBulkValues.Peer(ScimCircularBulkValues.Second, ScimCircularBulkValues.First, "Group"),
                ],
                cancellationToken);

        var resources = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var foreign = await resources.GetAsync(
            new ScimProvisioningScope("tenant", "foreign", "actor"),
            ScimIdentityResourceTypes.Group,
            id,
            cancellationToken);

        // Assert
        Assert.Null(foreign);
    }

    private static IScimBulkCycleStore CycleStore(
        AsyncServiceScope scope
    ) => scope.ServiceProvider.GetRequiredService<IScimResourceService>() as IScimBulkCycleStore
        ?? throw new InvalidOperationException("The resource service of the adapter creates no bulk cycles.");

    private static async Task<RowCounts> CountRowsAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var scope = host.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();

        return new RowCounts(
            await context
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken),
            await context
                .Set<ScimGroupMemberRecord>()
                .CountAsync(cancellationToken),
            await context
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken),
            await context
                .Set<ScimJournalInventory>()
                .CountAsync(cancellationToken));
    }

    private static async Task<string?> FirstMemberAsync(
        IScimResourceService resources,
        string id,
        CancellationToken cancellationToken
    ) => Assert
        .IsType<ScimResourceSnapshot>(
            await resources.GetAsync(
                ScimCircularBulkValues.Scope,
                ScimIdentityResourceTypes.Group,
                id,
                cancellationToken),
            exactMatch: false)
        .Resource
        .GetProperty("members")[0]
        .GetProperty("value")
        .GetString();

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record RowCounts(
        int Reservations,
        int Memberships,
        int Journal,
        int Inventories
    );
}
