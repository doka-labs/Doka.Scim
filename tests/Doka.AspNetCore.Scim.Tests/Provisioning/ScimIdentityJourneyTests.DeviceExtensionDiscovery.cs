namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly HashSet<string> s_serverUniqueDeviceAttributes =
    [
        "ble:deviceMacAddress",
        "ble:irk",
        "dpp:deviceMacAddress",
        "endpointAppsExt:deviceControlEnterpriseEndpoint",
        "endpointAppsExt:telemetryEnterpriseEndpoint",
    ];

    [Theory]
    [InlineData("ble", "deviceMacAddress", "string", false, true, false)]
    [InlineData("ble", "isRandom", "boolean", false, false, null)]
    [InlineData("ble", "separateBroadcastAddress", "string", true, false, false)]
    [InlineData(
        "ble",
        "irk",
        "string",
        false,
        false,
        false,
        "writeOnly",
        "never")]
    [InlineData("ble", "versionSupport", "string", true, true, false)]
    [InlineData("ble", "mobility", "boolean", false, false, null)]
    [InlineData("ble", "pairingMethods", "string", true, true, true)]
    [InlineData("dpp", "dppVersion", "integer", false, true, null)]
    [InlineData(
        "dpp",
        "bootstrapKey",
        "string",
        false,
        true,
        true,
        "writeOnly",
        "never")]
    [InlineData("dpp", "deviceMacAddress", "string", false, false, false)]
    [InlineData("dpp", "serialNumber", "string", false, false, false)]
    [InlineData("dpp", "bootstrappingMethod", "string", true, false, false)]
    [InlineData("dpp", "classChannel", "string", true, false, false)]
    [InlineData("ethernet-mab", "deviceMacAddress", "string", false, true, false)]
    [InlineData(
        "fido-device-onboard",
        "fdoVoucher",
        "string",
        false,
        true,
        false,
        "writeOnly",
        "never")]
    [InlineData("zigbee", "deviceEui64Address", "string", false, true, false)]
    [InlineData("zigbee", "versionSupport", "string", true, true, false)]
    [InlineData(
        "endpointAppsExt",
        "deviceControlEnterpriseEndpoint",
        "string",
        false,
        true,
        true,
        "readOnly")]
    [InlineData(
        "endpointAppsExt",
        "telemetryEnterpriseEndpoint",
        "string",
        false,
        false,
        true,
        "readOnly")]
    [InlineData("endpointAppsExt", "applications", "complex", true, true, null)]
    [InlineData("endpointAppsExt", "applications.value", "string", false, true, false)]
    [InlineData(
        "endpointAppsExt",
        "applications.$ref",
        "reference",
        false,
        true,
        true,
        "readOnly")]
    [InlineData(
        "pairingJustWorks",
        "key",
        "integer",
        false,
        true,
        false,
        "immutable")]
    [InlineData("pairingPassKey", "key", "integer", false, true, false)]
    [InlineData("pairingOOB", "key", "string", false, true, true)]
    [InlineData("pairingOOB", "randomNumber", "integer", false, true, null)]
    [InlineData("pairingOOB", "confirmationNumber", "integer", false, false, null)]
    public async Task GetDeviceExtensionSchema_Attribute_PublishesItsCharacteristics(
        string extension,
        string path,
        string type,
        bool multiValued,
        bool required,
        bool? caseExact,
        string mutability = "readWrite",
        string returned = "default"
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + DeviceExtensionSchema(extension),
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            DeviceExtensionSchema(extension),
            document
                .RootElement
                .GetProperty("id")
                .GetString());

        var descriptor = FindExtensionAttribute(document.RootElement, path);
        Assert.Equal(
            type,
            descriptor
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            multiValued,
            descriptor
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            required,
            descriptor
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            caseExact,
            descriptor.TryGetProperty("caseExact", out var exact)
                ? exact.GetBoolean()
                : null);

        Assert.Equal(
            mutability,
            descriptor
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            returned,
            descriptor
                .GetProperty("returned")
                .GetString());

        Assert.Equal(
            type is "boolean" or "complex"
                ? null
                : s_serverUniqueDeviceAttributes.Contains(extension + ":" + path)
                    ? "server"
                    : "none",
            descriptor.TryGetProperty("uniqueness", out var uniqueness)
                ? uniqueness.GetString()
                : null);
    }

    [Fact]
    public async Task GetDeviceExtensionSchema_ApplicationReference_ReferencesOnlyEndpointApps()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + DeviceExtensionSchema("endpointAppsExt"),
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);
        var descriptor = FindExtensionAttribute(document.RootElement, "applications.$ref");
        Assert.Equal(
            "EndpointApp",
            Assert
                .Single(
                    descriptor
                        .GetProperty("referenceTypes")
                        .EnumerateArray())
                .GetString());
    }

    private static string DeviceExtensionSchema(
        string extension
    ) => $"urn:ietf:params:scim:schemas:extension:{extension}:2.0:Device";

    private static JsonElement FindExtensionAttribute(
        JsonElement schema,
        string path
    )
    {
        var descriptor = schema;
        var children = "attributes";
        foreach (var name in path.Split('.'))
        {
            descriptor = descriptor
                .GetProperty(children)
                .EnumerateArray()
                .Single(child => child
                    .GetProperty("name")
                    .ValueEquals(name));

            children = "subAttributes";
        }

        return descriptor.Clone();
    }
}
