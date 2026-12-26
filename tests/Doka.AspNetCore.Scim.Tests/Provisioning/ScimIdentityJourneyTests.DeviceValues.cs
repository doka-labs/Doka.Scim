namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string NullKeyObject = """{"key":null}""";

    private const string PassKeyWithIdentity =
        """{"key":42,"id":"nested-id","externalId":"nested-external","meta":{"resourceType":"Nested"}}""";

    [Theory]
    [InlineData("\"0g:32:5F:FF:FE:E7:67:28\"")]
    [InlineData("\"50-32-5F-FF-FE-E7-67-28\"")]
    [InlineData("505")]
    public async Task PostZigbeeDevice_InvalidAddress_Returns400InvalidValueAndStoresNothing(
        string address
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Devices",
            DeviceActor,
            ZigbeeDeviceWith(address),
            cancellationToken);

        // Assert
        await AssertScimErrorAsync(refused, "invalidValue", cancellationToken);
        Assert.Equal(0, await CountDevicesAsync(null, cancellationToken));
    }

    [Fact]
    public async Task PutZigbeeDevice_InvalidAddress_Returns400InvalidValueAndKeepsTheDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await StoreDeviceAsync(ZigbeeDevice, cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Put,
            target,
            DeviceActor,
            ZigbeeDeviceWith("\"0:32:5F:FF:FE:E7:67:28\""),
            cancellationToken);

        // Assert
        await AssertScimErrorAsync(refused, "invalidValue", cancellationToken);
        await AssertDeviceUnchangedAsync(target, before, cancellationToken);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("0")]
    public async Task PostDevice_JustWorksMethodThatIsNoObject_Returns400InvalidValueAndStoresNothing(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Devices",
            DeviceActor,
            JustWorksDevice(method),
            cancellationToken);

        // Assert
        await AssertScimErrorAsync(refused, "invalidValue", cancellationToken);
        Assert.Equal(0, await CountDevicesAsync(null, cancellationToken));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("0")]
    public async Task PutDevice_JustWorksMethodThatIsNoObject_Returns400InvalidValueAndKeepsTheDevice(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await StoreDeviceAsync(JustWorksDevice(NullKeyObject), cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Put,
            target,
            DeviceActor,
            JustWorksDevice(method),
            cancellationToken);

        // Assert
        await AssertScimErrorAsync(refused, "invalidValue", cancellationToken);
        await AssertDeviceUnchangedAsync(target, before, cancellationToken);
    }

    [Fact]
    public async Task PatchDevice_JustWorksObjectWithoutTheKeyBesideAnUnchangedValue_KeepsTheDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await StoreDeviceAsync(JustWorksDevice(NullKeyObject), cancellationToken);

        // Act
        using var same = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            JustWorksPatch(
                $$"""{"op":"replace","value":{"{{Bluetooth}}":{"versionSupport":["5.4"],"{{JustWorks}}":{} } } }"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        await AssertDeviceUnchangedAsync(target, before, cancellationToken);
    }

    [Fact]
    public async Task PatchDevice_JustWorksDeselected_EndsTheMethodWithItsKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await StoreDeviceAsync(TwoMethodsDevice(), cancellationToken);

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            JustWorksPatch($$"""{"op":"remove","path":"{{Bluetooth}}:pairingMethods[value eq \"{{JustWorks}}\"]"}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var ble = (await ReadDeviceAsync(target, cancellationToken)).GetProperty(Bluetooth);
        Assert.Equal(
            [NoPairing],
            ble
                .GetProperty("pairingMethods")
                .EnumerateArray()
                .Select(method => method.GetString())
                .ToArray());

        Assert.False(ble.TryGetProperty(JustWorks, out _));
    }

    [Fact]
    public async Task GetDevices_JustWorksKeyEqualToANumber_FindsNoDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StoreDeviceAsync(JustWorksDevice(NullKeyObject), cancellationToken);

        // Act
        var found = await CountDevicesAsync(JustWorks + ":key eq 5", cancellationToken);

        // Assert
        Assert.Equal(0, found);
    }

    [Fact]
    public async Task GetDevice_OnlyTheJustWorksKeySelected_ReturnsTheNullKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await StoreDeviceAsync(JustWorksDevice(NullKeyObject), cancellationToken);

        // Act
        var selected = await ReadDeviceAsync(target + "?attributes=" + JustWorks + ":key", cancellationToken);

        // Assert
        Assert.False(selected.TryGetProperty("active", out _));
        Assert.Equal(
            JsonValueKind.Null,
            selected
                .GetProperty(Bluetooth)
                .GetProperty(JustWorks)
                .GetProperty("key")
                .ValueKind);
    }

    [Fact]
    public async Task GetDevice_JustWorksKeyExcluded_KeepsTheMethodSelectionAndTheStoredKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await StoreDeviceAsync(JustWorksDevice(NullKeyObject), cancellationToken);

        // Act
        var narrow = await ReadDeviceAsync(target + "?excludedAttributes=" + JustWorks + ":key", cancellationToken);

        // Assert
        var ble = narrow.GetProperty(Bluetooth);
        Assert.Equal([JustWorks], PairingMethods(narrow));
        Assert.False(ble.TryGetProperty(JustWorks, out var method) && method.TryGetProperty("key", out _));
        await AssertDeviceUnchangedAsync(target, before, cancellationToken);
    }

    [Theory]
    [InlineData("000042")]
    [InlineData("+1")]
    [InlineData("0x2A")]
    [InlineData("NaN")]
    public async Task PostDevice_PassKeyThatIsNoJsonNumber_Returns400InvalidSyntaxAndStoresNothing(
        string token
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Devices",
            DeviceActor,
            PassKeyDeviceWith("{\"key\":" + token + "}"),
            cancellationToken);

        // Assert
        await AssertScimErrorAsync(refused, "invalidSyntax", cancellationToken);
        Assert.Equal(0, await CountDevicesAsync(null, cancellationToken));
    }

    [Fact]
    public async Task PostDevice_CommonAttributesInsideAPairingObject_KeepsTheDeviceIdentity()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Devices",
            DeviceActor,
            PassKeyDeviceWith(PassKeyWithIdentity),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        AssertOwnIdentity(body.RootElement);
    }

    [Fact]
    public async Task PutDevice_CommonAttributesInsideAPairingObject_KeepsTheDeviceIdentity()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await StoreDeviceAsync(PassKeyDeviceWith("{\"key\":42}"), cancellationToken);

        // Act
        using var replaced = await SendAsync(
            HttpMethod.Put,
            target,
            DeviceActor,
            PassKeyDeviceWith(PassKeyWithIdentity),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var after = await ReadDeviceAsync(target, cancellationToken);
        Assert.Equal(
            before
                .GetProperty("id")
                .GetString(),
            after
                .GetProperty("id")
                .GetString());

        AssertOwnIdentity(after);
    }

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""", "resourceType", true, 1)]
    [InlineData("Device", "Devices", """{"active":true}""", "resourceType", false, 0)]
    [InlineData("Device", "Devices", """{"active":true}""", "version", true, 1)]
    [InlineData("Device", "Devices", """{"active":true}""", "version", false, 0)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, "resourceType", true, 1)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, "resourceType", false, 0)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, "version", true, 1)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, "version", false, 0)]
    public async Task GetDeviceResources_MetaFilter_MatchesOnlyTheStoredSpelling(
        string type,
        string collection,
        string fields,
        string attribute,
        bool exactCase,
        int found
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateDeviceResourceAsync(collection, MetadataDeviceInput(type, fields), cancellationToken);
        var stored = (await ReadDeviceAsync(collection + "/" + id, cancellationToken))
            .GetProperty("meta")
            .GetProperty(attribute)
            .GetString()
            ?? throw new InvalidOperationException("The resource has no " + attribute + ".");

        var candidate = exactCase
            ? stored
            : SwapCase(stored);

        if (!exactCase
            && candidate == stored)
        {
            throw new InvalidOperationException("The stored value has no other spelling.");
        }

        var filter = "meta." + attribute + " eq " + JsonSerializer.Serialize(candidate);

        // Act
        using var search = await SendAsync(
            HttpMethod.Get,
            collection + "?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var page = await ReadAsync(search, cancellationToken);
        Assert.Equal(
            found,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    private static string SwapCase(
        string value
    ) => string.Concat(
        value.Select(letter => char.IsUpper(letter)
            ? char.ToLowerInvariant(letter)
            : char.ToUpperInvariant(letter)));

    private static string ZigbeeDeviceWith(
        string address
    ) => ZigbeeDevice.Replace("\"" + ZigbeeAddress + "\"", address, StringComparison.Ordinal);

    private static string PassKeyDeviceWith(
        string method
    ) => JustWorksDevice(method)
        .Replace(JustWorks, PassKey, StringComparison.Ordinal);

    private static string TwoMethodsDevice() => JustWorksDevice(NullKeyObject)
        .Replace("\"pairingMethods\":[", "\"pairingMethods\":[\"" + NoPairing + "\",", StringComparison.Ordinal);

    /// <summary>Checks that the device has its own server identity and that the pairing object repeats none.</summary>
    private static void AssertOwnIdentity(
        JsonElement device
    )
    {
        Assert.NotEqual(
            "nested-id",
            device
                .GetProperty("id")
                .GetString());

        Assert.False(device.TryGetProperty("externalId", out _));
        Assert.Equal(
            "Device",
            device
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        var pairing = device
            .GetProperty(Bluetooth)
            .GetProperty(PassKey);

        Assert.All(["id", "externalId", "meta"], name => Assert.False(pairing.TryGetProperty(name, out _)));
    }

    private async Task AssertDeviceUnchangedAsync(
        string target,
        JsonElement before,
        CancellationToken cancellationToken
    ) => Assert.Equal(before.GetRawText(), (await ReadDeviceAsync(target, cancellationToken)).GetRawText());

    private async Task<int> CountDevicesAsync(
        string? filter,
        CancellationToken cancellationToken
    )
    {
        var query = filter is null
            ? string.Empty
            : "&filter=" + Uri.EscapeDataString(filter);

        var page = await ReadDeviceAsync("Devices?startIndex=1" + query, cancellationToken);

        return page
            .GetProperty("totalResults")
            .GetInt32();
    }

    private async Task<JsonElement> ReadDeviceAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(HttpMethod.Get, path, DeviceActor, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadAsync(response, cancellationToken);

        return body.RootElement.Clone();
    }

    private async Task<(string Target, JsonElement Before)> StoreDeviceAsync(
        string device,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateDeviceResourceAsync("Devices", device, cancellationToken);
        var target = "Devices/" + id;

        return (target, await ReadDeviceAsync(target, cancellationToken));
    }
}
