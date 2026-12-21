namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEnterpriseEndpointSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task CreateAsync_SecondDeviceOnASharedEndpoint_Returns409Uniqueness(
        int databaseLevel,
        int efLevel,
        bool sharedTelemetry,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: false, cancellationToken);
        await using var lab = await ScimEndpointUniquenessLab.StartAsync(
            host.Configure,
            sharedTelemetry,
            cancellationToken);

        // Act
        var outcome = await lab.CreateAsync(ScimEndpointUniquenessLab.Type, lab.Input);

        // Assert
        Assert.Equal((409, "uniqueness"), outcome);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task CreateAsync_DeviceOnTheSharedEndpointInAnotherTenant_Returns201(
        int databaseLevel,
        int efLevel,
        bool sharedTelemetry,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: false, cancellationToken);
        await using var lab = await ScimEndpointUniquenessLab.StartAsync(
            host.Configure,
            sharedTelemetry,
            cancellationToken);

        // Act
        var outcome = await lab.CreateInAnotherTenantAsync();

        // Assert
        Assert.Equal((201, (string?)null), outcome);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task CreateAsync_DeviceOnTheEndpointOfADeletedDevice_Returns201(
        int databaseLevel,
        int efLevel,
        bool sharedTelemetry,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: false, cancellationToken);
        await using var lab = await ScimEndpointUniquenessLab.StartAsync(
            host.Configure,
            sharedTelemetry,
            cancellationToken);

        await lab.ReleaseAsync();

        // Act
        var outcome = await lab.CreateAsync(ScimEndpointUniquenessLab.Type, lab.Input);

        // Assert
        Assert.Equal((201, (string?)null), outcome);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task CreateAsync_ConcurrentDevicesOnOneEndpoint_CreateOneAndRejectOneForUniqueness(
        int databaseLevel,
        int efLevel,
        bool sharedTelemetry,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: false, cancellationToken);
        await using var lab = await ScimEndpointUniquenessLab.StartAsync(
            host.Configure,
            sharedTelemetry,
            cancellationToken);

        await lab.ReleaseAsync();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = lab.CreateAsync(ScimEndpointUniquenessLab.Sensor, lab.SensorInput, start.Task);
        var right = lab.CreateAsync(ScimEndpointUniquenessLab.Type, lab.Input, start.Task);

        // Act
        start.SetResult();
        var outcomes = await Task.WhenAll(left, right);

        // Assert
        Assert.Equal(
            [201, 409],
            outcomes
                .Select(outcome => outcome.Status)
                .Order()
                .ToArray());

        Assert.All(
            outcomes.Where(outcome => outcome.Status == 409),
            outcome => Assert.Equal("uniqueness", outcome.ScimType));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task CreateAsync_ConcurrentDevicesOnOneEndpoint_StoreOneDevice(
        int databaseLevel,
        int efLevel,
        bool sharedTelemetry,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: false, cancellationToken);
        await using var lab = await ScimEndpointUniquenessLab.StartAsync(
            host.Configure,
            sharedTelemetry,
            cancellationToken);

        await lab.ReleaseAsync();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = lab.CreateAsync(ScimEndpointUniquenessLab.Sensor, lab.SensorInput, start.Task);
        var right = lab.CreateAsync(ScimEndpointUniquenessLab.Type, lab.Input, start.Task);

        // Act
        start.SetResult();
        await Task.WhenAll(left, right);

        // Assert
        Assert.Equal(1, await lab.CountDevicesAsync());
    }
}
