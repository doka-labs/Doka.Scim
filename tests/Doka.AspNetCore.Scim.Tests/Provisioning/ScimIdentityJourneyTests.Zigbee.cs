namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string ZigbeeSchema = "urn:ietf:params:scim:schemas:extension:zigbee:2.0:Device";
    private const string ZigbeeAddress = "50:32:5F:FF:FE:E7:67:28";

    private const string ZigbeeDevice = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{ZigbeeSchema}}}"],"active":true,
         "{{{ZigbeeSchema}}}":{"deviceEui64Address":"{{{ZigbeeAddress}}}","versionSupport":["3.0"]}}
        """;

    private const string UpdatedZigbeePatch = $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"{{{ZigbeeSchema}}}:deviceEui64Address","value":"00:12:4B:00:AB:CD:EF:01"},
         {"op":"replace","path":"{{{ZigbeeSchema}}}:versionSupport","value":["3.0","fixture-A"]}]}
        """;

    [Theory]
    [InlineData("deviceEui64Address", "\"50:32:5F:E7:67:28\"")]
    [InlineData("deviceEui64Address", "\"50325FFFFEE76728\"")]
    [InlineData("versionSupport", "[]")]
    [InlineData("versionSupport", "[3.0]")]
    public async Task PatchZigbeeDevice_InvalidAddressOrVersions_Returns400(
        string attribute,
        string jsonValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateZigbeeDeviceAsync(cancellationToken);

        // Act
        using var failure = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            InvalidZigbeePatch(attribute, jsonValue),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, failure.StatusCode);
    }

    // WHY: Rollback contract: the earlier valid operation in the refused patch must not be committed, so the device
    // keeps its version, its active state and its Zigbee extension.
    [Theory]
    [InlineData("deviceEui64Address", "\"50:32:5F:E7:67:28\"")]
    [InlineData("deviceEui64Address", "\"50325FFFFEE76728\"")]
    [InlineData("versionSupport", "[]")]
    [InlineData("versionSupport", "[3.0]")]
    public async Task PatchZigbeeDevice_InvalidAddressOrVersions_KeepsTheStoredDevice(
        string attribute,
        string jsonValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateZigbeeDeviceAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, DeviceActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        using var failure = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            InvalidZigbeePatch(attribute, jsonValue),
            cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, target, DeviceActor, cancellationToken);
        Assert.Equal(before.Headers.ETag, read.Headers.ETag);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.True(
            stored
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        var extension = stored.RootElement.GetProperty(ZigbeeSchema);
        Assert.Equal(
            ZigbeeAddress,
            extension
                .GetProperty("deviceEui64Address")
                .GetString());

        Assert.Equal(
            "3.0",
            Assert
                .Single(
                    extension
                        .GetProperty("versionSupport")
                        .EnumerateArray())
                .GetString());
    }

    [Fact]
    public async Task GetZigbeeSchema_Discovery_PublishesExactlyTheAddressAndVersions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + ZigbeeSchema,
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var schema = await ReadAsync(discovery, cancellationToken);
        var attributes = schema
            .RootElement
            .GetProperty("attributes")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            ["deviceEui64Address", "versionSupport"],
            attributes
                .Select(attribute => attribute
                    .GetProperty("name")
                    .GetString())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [InlineData("deviceEui64Address", false)]
    [InlineData("versionSupport", true)]
    public async Task GetZigbeeSchema_Attribute_IsARequiredCaseInsensitiveNonUniqueString(
        string name,
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + ZigbeeSchema,
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var schema = await ReadAsync(discovery, cancellationToken);
        var attributes = schema
            .RootElement
            .GetProperty("attributes")
            .EnumerateArray()
            .ToArray();

        var attribute = Assert.Single(
            attributes,
            item => item
                    .GetProperty("name")
                    .GetString()
                == name);

        Assert.Equal(
            multiValued,
            attribute
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.True(
            attribute
                .GetProperty("required")
                .GetBoolean());

        Assert.False(
            attribute
                .GetProperty("caseExact")
                .GetBoolean());

        Assert.Equal(
            "string",
            attribute
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "readWrite",
            attribute
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            attribute
                .GetProperty("returned")
                .GetString());

        Assert.Equal(
            "none",
            attribute
                .GetProperty("uniqueness")
                .GetString());
    }

    [Fact]
    public async Task GetZigbeeDevices_DuplicateAddressInAnotherCase_FindsEveryDeviceWithThatAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] ids =
        [
            (await CreateZigbeeDeviceAsync(cancellationToken))["Devices/".Length..],
            (await CreateZigbeeDeviceAsync(cancellationToken))["Devices/".Length..],
        ];

        var filter = ZigbeeSchema
            + ":deviceEui64Address eq "
            + JsonSerializer.Serialize(ZigbeeAddress.ToLowerInvariant());

        // Act
        using var page = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.NotEqual(ids[0], ids[1]);
        using var matches = await ReadAsync(page, cancellationToken);
        var found = matches
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(row => row
                .GetProperty("id")
                .GetString());

        Assert.Equal(ids.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task PatchZigbeeDevice_NewAddressAndVersions_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateZigbeeDeviceAsync(cancellationToken);

        // Act
        using var updated = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            UpdatedZigbeePatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
    }

    [Fact]
    public async Task GetZigbeeDevices_UpdatedAddressAndVersionInAnotherCase_FindsTheDeviceWithItsStoredVersions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateZigbeeDeviceAsync(cancellationToken);
        using var updated = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            UpdatedZigbeePatch,
            cancellationToken);

        var filter = ZigbeeSchema
            + ":deviceEui64Address eq \"00:12:4b:00:ab:cd:ef:01\" and "
            + ZigbeeSchema
            + ":versionSupport eq \"fixture-a\"";

        // Act
        using var page = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        using var found = await ReadAsync(page, cancellationToken);
        var match = Assert.Single(
            found
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            target["Devices/".Length..],
            match
                .GetProperty("id")
                .GetString());

        var versions = match
            .GetProperty(ZigbeeSchema)
            .GetProperty("versionSupport")
            .EnumerateArray();

        Assert.Collection(
            versions
                .Select(item => item.GetString())
                .Order(StringComparer.Ordinal),
            first => Assert.Equal("3.0", first),
            second => Assert.Equal("fixture-A", second));
    }

    private static string InvalidZigbeePatch(
        string attribute,
        string jsonValue
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"active","value":false},
         {"op":"replace","path":"{{{ZigbeeSchema}}}:{{{attribute}}}","value":{{{jsonValue}}}}]}
        """;

    private async Task<string> CreateZigbeeDeviceAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateDeviceResourceAsync("Devices", ZigbeeDevice, cancellationToken);

        return "Devices/" + id;
    }
}
