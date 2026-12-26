using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimManufacturerPolicyLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManufacturerSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task Post_TargetWithoutAGrant_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: Lab.WithTarget);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, reply.Status);
    }

    [Theory]
    [DatabaseLines(Lab.WithTarget)]
    [DatabaseLines(Lab.WithSharedTarget)]
    [DatabaseLines(Lab.WithOutboxTarget)]
    public async Task Post_TargetWithCompetingGrants_Returns409(
        int databaseLevel,
        int efLevel,
        string source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.AddGrantAsync("host-a");
        await lab.AddGrantAsync("host-b");

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: source);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_TargetsWithCompetingGrants_JournalStageAndQueueNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.AddGrantAsync("host-a");
        await lab.AddGrantAsync("host-b");
        var journal = await lab.CountJournalAsync();

        // Act
        // WHY: Each rejected target must leave the same empty state, so the posts run in order.
        await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: Lab.WithTarget);
        await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: Lab.WithSharedTarget);
        await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: Lab.WithOutboxTarget);

        // Assert
        Assert.Equal(journal, await lab.CountJournalAsync());
        Assert.Empty(await lab.ReadEffectsAsync());
        Assert.Empty(await lab.ReadDeliveryStatesAsync());
    }

    [Theory]
    [DatabaseLines(Lab.WithTarget)]
    [DatabaseLines(Lab.WithSharedTarget)]
    [DatabaseLines(Lab.WithOutboxTarget)]
    public async Task Post_TargetWithCompetingGrants_NamesNoGrantInTheErrorAndTheLogs(
        int databaseLevel,
        int efLevel,
        string source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var first = await lab.AddGrantAsync("host-a");
        var second = await lab.AddGrantAsync("host-b");

        // Act
        await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: source);

        // Assert
        Assert.NotEmpty(lab.Logs);
        var reported = string.Join('\n', lab.Wires.Concat(lab.Logs));
        Assert.DoesNotContain(first.ToString(), reported, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(second.ToString(), reported, StringComparison.OrdinalIgnoreCase);

        // WHY: The lab's own query names both authorities as literals, so the logged SQL text shows them for any data.
        var answered = string.Join('\n', lab.Wires);
        Assert.DoesNotContain("host-a", answered, StringComparison.Ordinal);
        Assert.DoesNotContain("host-b", answered, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines(Lab.WithTarget)]
    [DatabaseLines(Lab.WithSharedTarget)]
    [DatabaseLines(Lab.WithOutboxTarget)]
    public async Task Post_TargetWithOneGrant_StagesTheEffectForTheGrant(
        int databaseLevel,
        int efLevel,
        string source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var grant = await lab.AddGrantAsync("host-a");

        // Act
        var device = await lab.CreateAsync("device", Lab.Bluetooth(Lab.Mac), source);

        // Assert
        Assert.Equal([(device, grant)], await lab.ReadEffectsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_OutboxTargetWithOneGrant_QueuesAPendingMessage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.AddGrantAsync("host-a");

        // Act
        await lab.CreateAsync("queued", Lab.Bluetooth(Lab.Mac), Lab.WithOutboxTarget);

        // Assert
        Assert.Equal([ScimDeliveryState.Pending], await lab.ReadDeliveryStatesAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_MappedDeviceToANewAddressWithoutItsOwnGrant_Returns409WithoutAnyEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var grant = await lab.AddGrantAsync("host-a");
        var device = await lab.CreateAsync("device", Lab.Bluetooth(Lab.Mac), Lab.WithTarget);
        var journal = await lab.CountJournalAsync();

        // Act
        var reply = await lab.PatchAsync(
            device,
            Lab.WithTarget,
            new
            {
                op = "replace",
                path = Lab.Ble + ":deviceMacAddress",
                value = "C2:00:00:00:00:B0",
            });

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, reply.Status);
        Assert.Equal(journal, await lab.CountJournalAsync());
        Assert.Equal([(device, grant)], await lab.ReadEffectsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task IsAuthorizedAsync_QueuedDeviceWithItsGrant_ReturnsTrue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        _ = await lab.AddGrantAsync("host-a");
        var queued = await lab.CreateAsync("queued", Lab.Bluetooth(Lab.Mac), Lab.WithOutboxTarget);
        var receiver = lab.CreateReceiver();

        // Act
        var authorized = await receiver.IsAuthorizedAsync(
            Lab.OutboxOperation(queued),
            [Lab.Ble + ":deviceMacAddress"],
            cancellationToken);

        // Assert
        Assert.True(authorized);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_GrantRevokedAfterQueueing_ReturnsBlockedWithoutDelivering(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var grant = await lab.AddGrantAsync("host-a");
        _ = await lab.CreateAsync("queued", Lab.Bluetooth(Lab.Mac), Lab.WithOutboxTarget);
        await lab.RemoveGrantAsync(grant);
        var receiver = lab.CreateReceiver();

        // Act
        var progress = await lab.DispatchAsync(receiver);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.False(receiver.Delivered);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_GrantRevokedAfterQueueing_MarksTheMessageBlocked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var grant = await lab.AddGrantAsync("host-a");
        _ = await lab.CreateAsync("queued", Lab.Bluetooth(Lab.Mac), Lab.WithOutboxTarget);
        await lab.RemoveGrantAsync(grant);

        // Act
        await lab.DispatchAsync(lab.CreateReceiver());

        // Assert
        Assert.Equal([ScimDeliveryState.Blocked], await lab.ReadDeliveryStatesAsync());
    }
}
