namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimEntraActivationRaceSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Source = ScimEntraRaceInventory.Source;

    protected ScimEntraActivationRaceSpecification(
        TServer server
    ) : base(server) { }

    // WHY: An activation overlapping a conflicting write is one concurrency scenario; the contract is that the write
    // that arrives between the inventory check and the activation commit is rejected.
    [Theory]
    [DatabaseLines(ScimEntraRaceInventory.Create)]
    [DatabaseLines(ScimEntraRaceInventory.Rename)]
    [DatabaseLines(ScimEntraRaceInventory.Emails)]
    public async Task ChangeAsync_ConflictingWriteBetweenInventoryCheckAndActivationCommit_RejectsTheWrite(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: The callback runs while the host is alive, and the host is disposed before database.
        // ReSharper disable once AccessToDisposedClosure
        await using var host = await ScimEntraRuleHost.StartAsync(
            options => database.UseHost(options),
            cancellationToken);

        var inventory = await ScimEntraRaceInventory.SeedAsync(host, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Source);

        // Act
        var (change, write) = await host.OverlapAsync(
            ScimEntraRuleHost.SavesBinding,
            () => host.ChangeAsync(admin, "entra", 0, true, cancellationToken),
            () => inventory.WriteAsync(host, operation, cancellationToken),
            cancellationToken);

        // Assert
        Assert.True(change.Accepted);
        Assert.Equal(1, change.Revision);
        Assert.Empty(change.Conflicts);
        Assert.Equal(
            ScimEntraRuleHost.Conflict(ScimEntraRaceInventory.Detail(operation)),
            ScimEntraRuleHost.ErrorOf(write));

        Assert.Equal((true, 1), await host.StateAsync(Source, "entra", cancellationToken));
        var again = await ScimEntraRaceInventory.ActivateAgainAsync(host, 1, cancellationToken);
        Assert.True(again.Accepted);
        Assert.Empty(again.Conflicts);
    }

    // WHY: An activation arriving while a conflicting write is pending is one concurrency scenario; the contract is
    // that the activation never activates an inventory that the committed write makes conflicting.
    [Theory]
    [DatabaseLines(ScimEntraRaceInventory.Create, 0L, HttpStatusCode.Created)]
    [DatabaseLines(ScimEntraRaceInventory.Rename, 0L, HttpStatusCode.OK)]
    [DatabaseLines(ScimEntraRaceInventory.Emails, 0L, HttpStatusCode.OK)]
    [DatabaseLines(ScimEntraRaceInventory.Create, 2L, HttpStatusCode.Created)]
    [DatabaseLines(ScimEntraRaceInventory.Rename, 2L, HttpStatusCode.OK)]
    [DatabaseLines(ScimEntraRaceInventory.Emails, 2L, HttpStatusCode.OK)]
    public async Task ChangeAsync_ActivationWhileConflictingWriteIsPending_NeverActivatesConflictingInventory(
        int databaseLevel,
        int efLevel,
        string operation,
        long revision,
        HttpStatusCode written
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: PostgreSQL does not make a transaction wait for a row that does not exist yet. Before the first
        // activation of an inventory there is no coordination row, so there the activation passes the pending write;
        // ChangeAsync_FirstActivationOnPostgresWhileAWriteIsPending_WinsAndFailsTheWrite covers that engine.
        Assert.SkipWhen(
            database.Engine == "postgres" && revision == 0,
            "PostgreSQL lets the first activation pass the pending write.");

        // WHY: The callback runs while the host is alive, and the host is disposed before database.
        // ReSharper disable once AccessToDisposedClosure
        await using var host = await ScimEntraRuleHost.StartAsync(
            options => database.UseHost(options),
            cancellationToken);

        var inventory = await ScimEntraRaceInventory.SeedAsync(host, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Source);
        await ArrangeInactiveEntraAsync(host, admin, revision, cancellationToken);

        // Act
        var (write, change) = await host.OverlapAsync(
            ScimEntraRuleHost.SavesResource,
            () => inventory.WriteAsync(host, operation, cancellationToken),
            () => host.ChangeAsync(admin, "entra", revision, true, cancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(written, write.Status);
        Assert.False(change.Accepted);
        Assert.Equal(revision, change.Revision);
        Assert.Equal(
            inventory.ConflictsAfter(operation, write.Body),
            change
                .Conflicts
                .OrderBy(item => item.ResourceId, StringComparer.Ordinal)
                .ToArray());

        Assert.Equal((false, revision), await host.StateAsync(Source, "entra", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_FirstActivationOnPostgresWhileACreateIsPending_WinsAndRejectsTheRepeatedCreate(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipUnless(
            database.Engine == "postgres",
            "Only PostgreSQL lets the first activation pass a pending write.");

        // WHY: The callback runs while the host is alive, and the host is disposed before database.
        // ReSharper disable once AccessToDisposedClosure
        await using var host = await ScimEntraRuleHost.StartAsync(
            options => database.UseHost(options),
            cancellationToken);

        var inventory = await ScimEntraRaceInventory.SeedAsync(host, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Source);

        // Act
        var (write, change) = await ActivateWhileFirstWriteIsHeldAsync(
            host,
            inventory,
            admin,
            ScimEntraRaceInventory.Create,
            cancellationToken);

        // Assert
        Assert.Equal((true, 1), (change.Accepted, change.Revision));
        Assert.Empty(change.Conflicts);
        Assert.Equal(
            ScimEntraRuleHost.Conflict(ScimEntraRaceInventory.Detail(ScimEntraRaceInventory.Create)),
            ScimEntraRuleHost.ErrorOf(write));

        Assert.Equal((true, 1), await host.StateAsync(Source, "entra", cancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimEntraRaceInventory.Rename)]
    [DatabaseLines(ScimEntraRaceInventory.Emails)]
    public async Task ChangeAsync_FirstActivationOnPostgresWhileAWriteIsPending_WinsAndFailsTheWrite(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipUnless(
            database.Engine == "postgres",
            "Only PostgreSQL lets the first activation pass a pending write.");

        // WHY: The callback runs while the host is alive, and the host is disposed before database.
        // ReSharper disable once AccessToDisposedClosure
        await using var host = await ScimEntraRuleHost.StartAsync(
            options => database.UseHost(options),
            cancellationToken);

        var inventory = await ScimEntraRaceInventory.SeedAsync(host, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Source);

        // Act
        var (write, change) = await ActivateWhileFirstWriteIsHeldAsync(
            host,
            inventory,
            admin,
            operation,
            cancellationToken);

        // Assert
        Assert.Equal((true, 1), (change.Accepted, change.Revision));
        Assert.Empty(change.Conflicts);
        Assert.Equal(
            ScimEntraRuleHost.Error(HttpStatusCode.ServiceUnavailable, null, ScimEntraRaceInventory.BusyDetail),
            ScimEntraRuleHost.ErrorOf(write));

        Assert.Equal((true, 1), await host.StateAsync(Source, "entra", cancellationToken));
        Assert.Equal(
            ScimEntraRuleHost.Conflict(ScimEntraRaceInventory.Detail(operation)),
            ScimEntraRuleHost.ErrorOf(await inventory.WriteAsync(host, operation, cancellationToken)));

        var again = await ScimEntraRaceInventory.ActivateAgainAsync(host, 1, cancellationToken);
        Assert.True(again.Accepted);
        Assert.Empty(again.Conflicts);
    }

    /// <summary>
    /// Activates and deactivates the profile in turn until it stands inactive at the given revision; revision 0 leaves
    /// the inventory without a coordination row.
    /// </summary>
    private static async Task ArrangeInactiveEntraAsync(
        ScimEntraRuleHost host,
        ScimProvisioningScope admin,
        long revision,
        CancellationToken cancellationToken
    )
    {
        for (var current = 0L; current < revision; current++)
        {
            var change = await host.ChangeAsync(admin, "entra", current, current % 2 == 0, cancellationToken);
            if (!change.Accepted)
            {
                throw new InvalidOperationException("The profile could not be configured inactive.");
            }
        }
    }

    private static async Task<((HttpStatusCode Status, JsonElement Body) Write, ScimEntraChange Change)>
        ActivateWhileFirstWriteIsHeldAsync(
            ScimEntraRuleHost host,
            ScimEntraRaceInventory inventory,
            ScimProvisioningScope admin,
            string operation,
            CancellationToken cancellationToken
        )
    {
        var pending = host.Arm(ScimEntraRuleHost.SavesResource);

        // WHY: The task ends before the host is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var held = Task.Run(() => inventory.WriteAsync(host, operation, cancellationToken), cancellationToken);
        await ScimEntraRuleHost.ReachedAsync(pending.Reached, held, cancellationToken);
        var accepted = await host.ChangeAsync(admin, "entra", 0, true, cancellationToken);
        pending.Release();

        return (await held, accepted);
    }
}
