namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceDeleteTransportSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeletedSensorOfACollectionTarget_ConfirmsOneBackendWithdrawal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        var (_, sensor) = await ArrangeSensorAsync(lab, cancellationToken);
        await DeleteSensorAsync(lab, sensor, cancellationToken);

        // Act
        await lab.SettleDeliveriesAsync();

        // Assert
        Assert.Equal([ScimDeliveryState.Confirmed], await lab.ReadDeliveryStatesAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task Delete_SensorOverHttp_Returns204(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        var (_, sensor) = await ArrangeSensorAsync(lab, cancellationToken);

        // Act
        var status = await DeleteSensorAsync(lab, sensor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Get_SensorAfterItsWithdrawal_Returns404WhileTheStandardDeviceRemains(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        var (standard, sensor) = await ArrangeSensorAsync(lab, cancellationToken);
        await DeleteSensorAsync(lab, sensor, cancellationToken);
        await lab.SettleDeliveriesAsync();

        // Act
        using var missing = await lab.Client.GetAsync(
            new Uri("Sensors/" + sensor, UriKind.Relative),
            cancellationToken);

        using var retained = await lab.Client.GetAsync(
            new Uri("Devices/" + standard, UriKind.Relative),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retained.StatusCode);
        using var body = await JsonDocument.ParseAsync(
            await retained.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);

        Assert.Equal(
            standard,
            body
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "Device",
            body
                .RootElement
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeletedSensor_WithdrawsOnlyTheContributionOfTheSensor(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        var (standard, sensor) = await ArrangeSensorAsync(lab, cancellationToken);
        await DeleteSensorAsync(lab, sensor, cancellationToken);

        // Act
        await lab.SettleDeliveriesAsync();

        // Assert
        Assert.Equal(["backend"], await lab.ReadOwnersAsync(standard));
        Assert.Empty(await lab.ReadOwnersAsync(sensor));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeletedSensor_RecordsTwoReceiptsWithTheSensorCollection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        var (standard, sensor) = await ArrangeSensorAsync(lab, cancellationToken);
        await DeleteSensorAsync(lab, sensor, cancellationToken);

        // Act
        await lab.SettleDeliveriesAsync();

        // Assert
        var evidence = await lab.ReadReceiptsAsync(sensor);
        Assert.Equal(2, evidence.Count);
        Assert.All(evidence, row => Assert.Equal("Sensor", row.ResourceType));
        Assert.All(evidence, row => Assert.Equal("/Sensors", row.ResourceEndpoint));
        Assert.All(evidence, row => Assert.Equal(ScimDeviceDeleteTransportValues.Sensor.BaseSchema.Id, row.SchemaId));
        Assert.Empty(await lab.ReadReceiptsAsync(standard));
    }

    /// <summary>Creates a standard device and a sensor over HTTP, each with a backend contribution.</summary>
    private static async Task<(string Standard, string Sensor)> ArrangeSensorAsync(
        DeleteLab lab,
        CancellationToken cancellationToken
    )
    {
        lab.UseCredential("backend");
        var standard = await CreateOverHttpAsync(lab, "Devices", cancellationToken);
        var sensor = await CreateOverHttpAsync(lab, "Sensors", cancellationToken);
        await lab.AddBindingsAsync(standard, 7, "backend");
        await lab.AddBindingsAsync(sensor, 7, "backend");

        return (standard, sensor);
    }

    private static async Task<HttpStatusCode> DeleteSensorAsync(
        DeleteLab lab,
        string sensor,
        CancellationToken cancellationToken
    )
    {
        using var deleted = await lab.Client.DeleteAsync(
            new Uri("Sensors/" + sensor, UriKind.Relative),
            cancellationToken);

        return deleted.StatusCode;
    }

    private static async Task<string> CreateOverHttpAsync(
        DeleteLab lab,
        string collection,
        CancellationToken cancellationToken
    )
    {
        using var input = new StringContent(
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimDeviceDeleteTransportValues.Sensor.BaseSchema.Id },
                    active = true,
                }),
            Encoding.UTF8,
            "application/scim+json");

        using var response = await lab.Client.PostAsync(
            new Uri(collection, UriKind.Relative),
            input,
            cancellationToken);

        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);

        return json
                .RootElement
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created device has no id.");
    }
}
