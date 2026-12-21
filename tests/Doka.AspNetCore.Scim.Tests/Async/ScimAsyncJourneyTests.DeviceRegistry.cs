namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string CoreSchemaPrefix = "urn:ietf:params:scim:schemas:core:2.0:";

    private static readonly string[] s_deviceContainers =
    [
        "ble",
        "ethernet-mab",
        "fido-device-onboard",
        "dpp",
        "endpointAppsExt",
        "zigbee",
    ];

    private static readonly string[] s_pairingMethods =
    [
        "pairingJustWorks",
        "pairingOOB",
        "pairingPassKey",
        "pairingNull",
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> RegisteredDeviceSchemas { get; } = new(
        s_deviceContainers
            .Concat(s_pairingMethods)
            .Select(DeviceExtension)
            .Prepend(CoreSchemaPrefix + "Device")
            .Prepend(CoreSchemaPrefix + "EndpointApp"));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> DeviceExtensionsOutsideTheirContext { get; } = new(
        s_deviceContainers
            .Concat(s_pairingMethods)
            .SelectMany(name => new[] { "EndpointApps", "Users", "Groups" }.Select(endpoint => (name, endpoint))));

    [Theory]
    [InlineData("Device")]
    [InlineData("EndpointApp")]
    public async Task GetResourceType_DeviceRegistry_PublishesTheCoreSchemaAndEndpoint(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Get, "ResourceTypes/" + type, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var descriptor = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            CoreSchemaPrefix + type,
            descriptor
                .GetProperty("schema")
                .GetString());

        Assert.Equal(
            "/" + type + "s",
            descriptor
                .GetProperty("endpoint")
                .GetString());
    }

    [Fact]
    public async Task GetResourceType_Device_ListsEveryContainerExtensionAsOptional()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Get, "ResourceTypes/Device", cancellationToken);

        // Assert
        var extensions = (await ReadAsync(response, cancellationToken))
            .GetProperty("schemaExtensions")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            s_deviceContainers
                .Select(DeviceExtension)
                .Order(StringComparer.Ordinal),
            extensions
                .Select(item => item
                    .GetProperty("schema")
                    .GetString())
                .Order(StringComparer.Ordinal));

        Assert.All(
            extensions,
            item => Assert.False(
                item
                    .GetProperty("required")
                    .GetBoolean()));
    }

    [Fact]
    public async Task GetResourceType_EndpointApp_HasNoSchemaExtensions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Get, "ResourceTypes/EndpointApp", cancellationToken);

        // Assert
        Assert.False((await ReadAsync(response, cancellationToken)).TryGetProperty("schemaExtensions", out _));
    }

    [Theory]
    [MemberData(nameof(RegisteredDeviceSchemas))]
    public async Task GetSchemas_RegisteredDeviceSchema_IsListed(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await SendAsync(HttpMethod.Get, "Schemas", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains(
            id,
            (await ReadAsync(list, cancellationToken))
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(schema => schema
                .GetProperty("id")
                .GetString()));
    }

    [Theory]
    [MemberData(nameof(RegisteredDeviceSchemas))]
    public async Task GetSchema_RegisteredDeviceSchema_ReturnsItUnderItsId(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Get, "Schemas/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            id,
            (await ReadAsync(response, cancellationToken))
            .GetProperty("id")
            .GetString());
    }

    [Fact]
    public async Task GetSchema_PairingNull_HasNoAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "Schemas/" + DeviceExtension("pairingNull"),
            cancellationToken);

        // Assert
        Assert.Empty(
            (await ReadAsync(response, cancellationToken))
            .GetProperty("attributes")
            .EnumerateArray());
    }

    [Theory]
    [MemberData(nameof(DeviceExtensionsOutsideTheirContext))]
    public async Task PostResource_DeviceExtensionOutsideTheDeviceContext_Returns400(
        string name,
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = DeviceExtensionMisuse(endpoint, DeviceExtension(name));

        // Act
        using var refused = await SendAsync(HttpMethod.Post, endpoint, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Theory]
    [InlineData("pairingJustWorks")]
    [InlineData("pairingOOB")]
    [InlineData("pairingPassKey")]
    [InlineData("pairingNull")]
    [InlineData("near-match")]
    public async Task PostDevice_PairingMethodOrUnknownExtensionAsDeviceExtension_Returns400(
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var misplaced = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { CoreSchemaPrefix + "Device", DeviceExtension(name) },
                active = true,
            });

        // Act
        using var refused = await SendAsync(HttpMethod.Post, "Devices", misplaced, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    private static string DeviceExtension(
        string name
    ) => "urn:ietf:params:scim:schemas:extension:" + name + ":2.0:Device";

    private static string DeviceExtensionMisuse(
        string endpoint,
        string extension
    ) => endpoint switch
    {
        "EndpointApps" => JsonSerializer.Serialize(
            new
            {
                schemas = new[] { CoreSchemaPrefix + "EndpointApp", extension },
                applicationType = "telemetry",
                applicationName = "registered",
            }),
        "Users" => JsonSerializer.Serialize(
            new
            {
                schemas = new[] { CoreSchemaPrefix + "User", extension },
                userName = "registered",
            }),
        _ => JsonSerializer.Serialize(
            new
            {
                schemas = new[] { CoreSchemaPrefix + "Group", extension },
                displayName = "registered",
            }),
    };
}
