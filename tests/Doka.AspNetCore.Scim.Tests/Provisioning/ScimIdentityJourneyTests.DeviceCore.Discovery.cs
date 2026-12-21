namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string CacheProofDevices = "/cache-proof/Devices";
    private const string SensorMudUrl = "https://devices.example/MUD/Sensor.json";

    [Fact]
    public async Task PostDevice_Anonymous_Returns401()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymousInput = new StringContent(
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimDeviceSchemas.Device.Id },
                    active = true,
                }),
            Encoding.UTF8,
            "application/scim+json");

        // Act
        using var anonymous = await Client.PostAsync(
            new Uri(CacheProofDevices, UriKind.Relative),
            anonymousInput,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task GetDeviceSchema_Discovery_PublishesTheSchemaIdAndReadOnlyGroups()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + ScimDeviceSchemas.Device.Id,
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var metadata = await ReadAsync(discovery, cancellationToken);
        var fields = SchemaFields(metadata.RootElement);
        Assert.Equal(
            ScimDeviceSchemas.Device.Id,
            metadata
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "readOnly",
            fields["groups"]
                .GetProperty("mutability")
                .GetString());
    }

    [Theory]
    [InlineData("displayName", "string", false, false, "none")]
    [InlineData("active", "boolean", true, null, null)]
    [InlineData("mudUrl", "string", false, true, "none")]
    public async Task GetDeviceSchema_CoreAttribute_DescribesTypeRequirementCaseAndUniqueness(
        string name,
        string type,
        bool required,
        bool? exact,
        string? uniqueness
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + ScimDeviceSchemas.Device.Id,
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var metadata = await ReadAsync(discovery, cancellationToken);
        var fields = SchemaFields(metadata.RootElement);
        var field = fields[name];
        Assert.Equal(
            type,
            field
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            required,
            field
                .GetProperty("required")
                .GetBoolean());

        Assert.False(
            field
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            exact,
            field.TryGetProperty("caseExact", out var sensitivity)
                ? sensitivity.GetBoolean()
                : null);

        Assert.Equal(
            "readWrite",
            field
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            field
                .GetProperty("returned")
                .GetString());

        Assert.Equal(
            uniqueness,
            field.TryGetProperty("uniqueness", out var published)
                ? published.GetString()
                : null);
    }

    [Fact]
    public async Task PostDevice_WithoutRequiredActive_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var input = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimDeviceSchemas.Device.Id },
                displayName = "Sensor",
            });

        // Act
        using var missing = await SendAsync(HttpMethod.Post, CacheProofDevices, DeviceActor, input, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostDevice_CoreAttributes_StoresThemAsSent(
        bool active
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            CacheProofDevices,
            DeviceActor,
            SensorInput(active),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        var id = body
            .RootElement
            .GetProperty("id")
            .GetString();

        using var read = await SendAsync(HttpMethod.Get, CacheProofDevices + "/" + id, DeviceActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            active,
            stored
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(
            SensorMudUrl,
            stored
                .RootElement
                .GetProperty("mudUrl")
                .GetString());

        Assert.Equal(
            "Sensor",
            stored
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [InlineData("displayName eq \"sensor\"", 2)]
    [InlineData("mudUrl eq \"" + SensorMudUrl + "\"", 2)]
    [InlineData("mudUrl eq \"https://devices.example/mud/sensor.json\"", 0)]
    public async Task GetDevices_CoreAttributeFilter_MatchesByTheDiscoveredCaseRule(
        string filter,
        int matched
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] ids =
        [
            await CreateSensorAsync(true, cancellationToken),
            await CreateSensorAsync(false, cancellationToken),
        ];

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            CacheProofDevices + "?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        var found = page
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(row => Assert.IsType<string>(
                row
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ids
                .Order(StringComparer.Ordinal)
                .Take(matched)
                .ToArray(),
            found);
    }

    private static Dictionary<string, JsonElement> SchemaFields(
        JsonElement schema
    ) => schema
        .GetProperty("attributes")
        .EnumerateArray()
        .ToDictionary(
            field => Assert.IsType<string>(
                field
                    .GetProperty("name")
                    .GetString(),
                exactMatch: false),
            field => field.Clone());

    private static string SensorInput(
        bool active
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimDeviceSchemas.Device.Id },
            active,
            displayName = "Sensor",
            mudUrl = SensorMudUrl,
        });

    private async Task<string> CreateSensorAsync(
        bool active,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateDeviceResourceAsync(CacheProofDevices, SensorInput(active), cancellationToken);

        return id;
    }
}
