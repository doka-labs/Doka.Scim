namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PassKey = ScimSchemaUris.PairingPassKey;

    private const string PassKeyDevice = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{Bluetooth}}}"],"active":true,
         "{{{Bluetooth}}}":{"deviceMacAddress":"02:00:00:00:00:02","versionSupport":["5.4"],
         "pairingMethods":["{{{PassKey}}}"],"{{{PassKey}}}":{"key":42} }}
        """;

    private const string SixOctetBleAddress = "02:AA:BB:CC:DD:EE";

    private const string TwoMethodDevice = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{Bluetooth}}}"],"active":true,
         "{{{Bluetooth}}}":{"deviceMacAddress":"02:00:00:00:00:02","versionSupport":["5.4"],
         "pairingMethods":["{{{JustWorks}}}","{{{PassKey}}}"],"{{{JustWorks}}}":{"key":null},
         "{{{PassKey}}}":{"key":42} }}
        """;

    [Fact]
    public async Task PostDevice_ExplicitAddressModeWithoutTheFieldGrant_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<Access>()
            .ProtectBleAddressMode = true;

        var explicitMode = JsonNode
                .Parse(PassKeyDevice)
                ?.AsObject()
            ?? throw new InvalidOperationException("The device fixture is not an object.");

        var bluetooth = explicitMode[Bluetooth] as JsonObject
            ?? throw new InvalidOperationException("The device fixture has no Bluetooth extension.");

        bluetooth["isRandom"] = false;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Devices",
            "cache",
            explicitMode.ToJsonString(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task PostDevice_ExplicitAddressModeHiddenFromTheCaller_IgnoresItAndCreates()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<Access>()
            .HideBleAddressMode = true;

        var explicitMode = JsonNode
                .Parse(PassKeyDevice)
                ?.AsObject()
            ?? throw new InvalidOperationException("The device fixture is not an object.");

        var bluetooth = explicitMode[Bluetooth] as JsonObject
            ?? throw new InvalidOperationException("The device fixture has no Bluetooth extension.");

        bluetooth["isRandom"] = false;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Devices",
            "cache",
            explicitMode.ToJsonString(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, refused.StatusCode);
    }

    [Fact]
    public async Task PostDevice_AddressModeHiddenFromTheCaller_OmitsTheServerDefaultFromTheReceipt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<Access>()
            .HideBleAddressMode = true;

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Devices", "cache", PassKeyDevice, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);
        Assert.False(
            receipt
                .RootElement
                .GetProperty(Bluetooth)
                .TryGetProperty("isRandom", out _));
    }

    [Fact]
    public async Task GetDevice_SelectingAnAddressModeHiddenFromTheCaller_OmitsIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<Access>()
            .HideBleAddressMode = true;

        var path = await CreateDeviceAsync(PassKeyDevice, cancellationToken);

        // Act
        using var limited = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=" + Uri.EscapeDataString(Bluetooth + ":isRandom"),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, limited.StatusCode);
        using var limitedBody = await ReadAsync(limited, cancellationToken);
        Assert.False(
            limitedBody.RootElement.TryGetProperty(Bluetooth, out var extension)
            && extension.TryGetProperty("isRandom", out _));
    }

    [Fact]
    public async Task GetDevice_AddressModeVisibleAgain_ReturnsTheServerDefaultFalse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var grant = App.Services.GetRequiredService<Access>();
        grant.HideBleAddressMode = true;
        var path = await CreateDeviceAsync(PassKeyDevice, cancellationToken);
        grant.HideBleAddressMode = false;

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var initial = await ReadAsync(fetched, cancellationToken);
        Assert.False(
            initial
                .RootElement
                .GetProperty(Bluetooth)
                .GetProperty("isRandom")
                .GetBoolean());
    }

    [Fact]
    public async Task PutDevice_ClientMetaAndInactiveState_KeepsIdentityTypeAndServerDefault()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDeviceAsync(PassKeyDevice, cancellationToken);
        var replacement = Assert
            .IsType<JsonNode>(JsonNode.Parse(PassKeyDevice), exactMatch: false)
            .AsObject();

        replacement["meta"] = new JsonObject { ["resourceType"] = "ClientSupplied" };
        replacement["active"] = false;

        // Act
        using var put = await SendAsync(HttpMethod.Put, path, "cache", replacement.ToJsonString(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        using var replaced = await ReadAsync(put, cancellationToken);
        using var fresh = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        using var stored = await ReadAsync(fresh, cancellationToken);
        AssertReplacedDevice(replaced.RootElement, path);
        AssertReplacedDevice(stored.RootElement, path);
    }

    private static void AssertReplacedDevice(
        JsonElement resource,
        string path
    )
    {
        Assert.Equal(
            path["Devices/".Length..],
            resource
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "Device",
            resource
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.False(
            resource
                .GetProperty("active")
                .GetBoolean());

        Assert.False(
            resource
                .GetProperty(Bluetooth)
                .GetProperty("isRandom")
                .GetBoolean());
    }

    private async Task<string> CreateDeviceAsync(
        string body,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Devices", "cache", body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);

        return "Devices/"
            + receipt
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    [Theory]
    [InlineData("\"02:AA:BB:CC:DD\"")]
    [InlineData("\"02:AA:BB:CC:DD:EE:FF\"")]
    [InlineData("\"02:GG:BB:CC:DD:EE\"")]
    [InlineData("[\"02:AA:BB:CC:DD:EE\"]")]
    public async Task PatchDevice_AddressWithoutSixHexOctets_Returns400WithoutChange(
        string invalidJson
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string body = $$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{Bluetooth}}}"],"active":true,
             "{{{Bluetooth}}}":{"deviceMacAddress":"{{{SixOctetBleAddress}}}","versionSupport":["5.4"],
             "pairingMethods":["{{{JustWorks}}}"],"{{{JustWorks}}}":{"key":null} }}
            """;

        using var created = await SendAsync(HttpMethod.Post, "Devices", "cache", body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var first = await ReadAsync(created, cancellationToken);
        var target = "Devices/"
            + first
                .RootElement
                .GetProperty("id")
                .GetString();

        var patch = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"{{{Bluetooth}}}:deviceMacAddress","value":{{{invalidJson}}}}]}
            """;

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, target, "cache", patch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var read = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(created.Headers.ETag, read.Headers.ETag);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            SixOctetBleAddress,
            stored
                .RootElement
                .GetProperty(Bluetooth)
                .GetProperty("deviceMacAddress")
                .GetString());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchDevice_MethodObjectsWithoutTheWriteGrant_Returns403(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateBareDeviceAsync(cancellationToken);

        // Act
        using var denied = await SendAsync(
            HttpMethod.Patch,
            path,
            "restricted",
            MethodObjectsPatch(verb, [JustWorks, PassKey]),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchDevice_MethodObjectOutsideTheSelection_Returns400WithoutChange(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateBareDeviceAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        using var initial = await ReadAsync(before, cancellationToken);

        // Act
        using var orphan = await SendAsync(
            HttpMethod.Patch,
            path,
            "cache",
            MethodObjectsPatch(verb, [PassKey]),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, orphan.StatusCode);
        using var unchanged = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        using var original = await ReadAsync(unchanged, cancellationToken);
        Assert.False(original.RootElement.TryGetProperty(Bluetooth, out _));
        Assert.Equal(
            initial
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            original
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchDevice_MethodObjectsWithTheirSelection_StoresThemUnderTheBluetoothSchemaOnly(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateBareDeviceAsync(cancellationToken);

        // Act
        using var applied = await SendAsync(
            HttpMethod.Patch,
            path,
            "cache",
            MethodObjectsPatch(verb, [JustWorks, PassKey]),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        using var get = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var result = await ReadAsync(get, cancellationToken);
        var ble = result.RootElement.GetProperty(Bluetooth);
        Assert.Equal(
            JsonValueKind.Null,
            ble
                .GetProperty(JustWorks)
                .GetProperty("key")
                .ValueKind);

        Assert.Equal(
            42,
            ble
                .GetProperty(PassKey)
                .GetProperty("key")
                .GetInt32());

        var schemas = result
            .RootElement
            .GetProperty("schemas")
            .EnumerateArray()
            .Select(entry => entry.GetString())
            .ToArray();

        Assert.Contains(Bluetooth, schemas);
        Assert.DoesNotContain(PassKey, schemas);
        Assert.DoesNotContain(JustWorks, schemas);
    }

    private Task<string> CreateBareDeviceAsync(
        CancellationToken cancellationToken
    ) => CreateDeviceAsync(
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device"],"active":true}""",
        cancellationToken);

    private static string MethodObjectsPatch(
        string verb,
        string[] selection
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
        {"op":"{{{verb}}}","value":{"{{{Bluetooth}}}":{
        "{{{JustWorks}}}":{"key":null},"{{{PassKey}}}":{"key":42},"versionSupport":["5.4"],
        "deviceMacAddress":"02:00:00:00:00:02","pairingMethods":{{{JsonSerializer.Serialize(selection)}}} } } }]}
        """;

    [Theory]
    [InlineData("versionSupport", false)]
    [InlineData("pairingMethods", true)]
    public async Task GetBluetoothSchema_ListAttribute_PublishesARequiredMultiValuedString(
        string name,
        bool caseExact
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + Bluetooth,
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var schema = await ReadAsync(discovery, cancellationToken);
        var field = Assert.Single(
            schema
                .RootElement
                .GetProperty("attributes")
                .EnumerateArray(),
            item => item
                    .GetProperty("name")
                    .GetString()
                == name);

        Assert.Equal(
            "string",
            field
                .GetProperty("type")
                .GetString());

        Assert.True(
            field
                .GetProperty("required")
                .GetBoolean());

        Assert.True(
            field
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            caseExact,
            field
                .GetProperty("caseExact")
                .GetBoolean());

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
            "none",
            field
                .GetProperty("uniqueness")
                .GetString());
    }

    [Theory]
    [InlineData("versionSupport")]
    [InlineData("pairingMethods")]
    public async Task PostDevice_MissingRequiredBluetoothList_Returns400InvalidValue(
        string required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var incomplete = Assert
            .IsType<JsonNode>(JsonNode.Parse(TwoMethodDevice), exactMatch: false)
            .AsObject();

        if (!Assert
            .IsType<JsonNode>(incomplete[Bluetooth], exactMatch: false)
            .AsObject()
            .Remove(required))
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        // Act
        using var failed = await SendAsync(
            HttpMethod.Post,
            "Devices",
            "cache",
            incomplete.ToJsonString(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        using var error = await ReadAsync(failed, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task PatchDevice_ReplaceVersionSupport_KeepsPairingMethodsAndTheirKeys()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDeviceAsync(TwoMethodDevice, cancellationToken);

        // Act
        using var updated = await SendAsync(
            HttpMethod.Patch,
            path,
            "cache",
            BluetoothListPatch("versionSupport", """["5.4","Fixture-A"]"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        await AssertBluetoothListsAsync(path, cancellationToken);
    }

    [Theory]
    [InlineData("versionSupport", "[]")]
    [InlineData("versionSupport", "[5.4]")]
    [InlineData("pairingMethods", "[]")]
    public async Task PatchDevice_InvalidBluetoothList_Returns400WithoutChange(
        string attribute,
        string invalid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateVersionedDeviceAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        using var rejection = await SendAsync(
            HttpMethod.Patch,
            path,
            "cache",
            BluetoothListPatch(attribute, invalid),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejection.StatusCode);
        using var after = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
        await AssertBluetoothListsAsync(path, cancellationToken);
    }

    [Theory]
    [InlineData("justWorks", 1)]
    [InlineData("passKey", 1)]
    [InlineData("passKeyUpperCase", 0)]
    public async Task SearchDevices_VersionAndPairingMethodFilter_MatchesTheVersionIgnoringCaseAndTheMethodExactly(
        string method,
        int matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateVersionedDeviceAsync(cancellationToken);
        var literal = method switch
        {
            "justWorks" => JustWorks,
            "passKey" => PassKey,
            _ => PassKey.ToUpperInvariant(),
        };

        var filter = Bluetooth
            + ":versionSupport eq \"fixture-a\" and "
            + Bluetooth
            + ":pairingMethods eq "
            + JsonSerializer.Serialize(literal);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            Enumerable
                .Repeat(path["Devices/".Length..], matches)
                .ToArray(),
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(result => result
                    .GetProperty("id")
                    .GetString())
                .ToArray());
    }

    private async Task<string> CreateVersionedDeviceAsync(
        CancellationToken cancellationToken
    )
    {
        var path = await CreateDeviceAsync(TwoMethodDevice, cancellationToken);
        using var updated = await SendAsync(
            HttpMethod.Patch,
            path,
            "cache",
            BluetoothListPatch("versionSupport", """["5.4","Fixture-A"]"""),
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, updated.StatusCode);

        return path;
    }

    private static string BluetoothListPatch(
        string attribute,
        string value
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
        {"op":"replace","path":"{{{Bluetooth}}}:{{{attribute}}}","value":{{{value}}}}]}
        """;

    private async Task AssertBluetoothListsAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        using var stored = await ReadAsync(read, cancellationToken);
        var ble = stored.RootElement.GetProperty(Bluetooth);
        var versions = ble
            .GetProperty("versionSupport")
            .EnumerateArray()
            .Select(item => item.GetString())
            .Order(StringComparer.Ordinal);

        Assert.Collection(versions, first => Assert.Equal("5.4", first), second => Assert.Equal("Fixture-A", second));
        Assert.Equal(
            2,
            ble
                .GetProperty("pairingMethods")
                .GetArrayLength());

        Assert.Equal(
            JsonValueKind.Null,
            ble
                .GetProperty(JustWorks)
                .GetProperty("key")
                .ValueKind);

        Assert.Equal(
            42,
            ble
                .GetProperty(PassKey)
                .GetProperty("key")
                .GetInt32());
    }
}
