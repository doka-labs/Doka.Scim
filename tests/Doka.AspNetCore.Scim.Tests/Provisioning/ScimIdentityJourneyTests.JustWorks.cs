namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string JustWorks = "urn:ietf:params:scim:schemas:extension:pairingJustWorks:2.0:Device";
    private const string Bluetooth = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";

    private const string MissingJustWorksPatch = $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
        {"op":"replace","path":"active","value":false},{"op":"add","path":"{{JustWorks}}:key","value":null}]}
        """;

    public static TheoryData<bool, string[]> JustWorksKeyRefusedRows => new()
    {
        { false, [] },
        { true, [NoPairing] },
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchDevice_JustWorksKeyWithoutWriteGrant_Returns403(
        bool hasBluetooth
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePairingDeviceAsync(hasBluetooth, cancellationToken);

        // Act
        using var denied = await SendAsync(
            HttpMethod.Patch,
            path,
            "restricted",
            MissingJustWorksPatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchDevice_JustWorksKeyWithoutTheMethod_Returns400NoTarget(
        bool hasBluetooth
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePairingDeviceAsync(hasBluetooth, cancellationToken);

        // Act
        using var absent = await SendAsync(
            HttpMethod.Patch,
            path,
            "source-a",
            MissingJustWorksPatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, absent.StatusCode);
        using var error = await ReadAsync(absent, cancellationToken);
        Assert.Equal(
            "noTarget",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: neither the forbidden nor the failed patch may commit the earlier active change, so the
    // device keeps its version, its active state and its pairing methods.
    [Theory]
    [MemberData(nameof(JustWorksKeyRefusedRows))]
    public async Task PatchDevice_JustWorksKeyRefused_KeepsTheStoredDevice(
        bool hasBluetooth,
        string[] pairing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePairingDeviceAsync(hasBluetooth, cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged device has no version.");
        }

        // Act
        using var denied = await SendAsync(
            HttpMethod.Patch,
            path,
            "restricted",
            MissingJustWorksPatch,
            cancellationToken);

        using var absent = await SendAsync(
            HttpMethod.Patch,
            path,
            "source-a",
            MissingJustWorksPatch,
            cancellationToken);

        // Assert
        using var after = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
        using var current = await ReadAsync(after, cancellationToken);
        Assert.True(
            current
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(hasBluetooth, current.RootElement.TryGetProperty(Bluetooth, out var ble));
        Assert.False(hasBluetooth && ble.TryGetProperty(JustWorks, out _));
        Assert.Equal(pairing, PairingMethods(current.RootElement));
    }

    /// <summary>Reads the pairing methods of a device; a device without the Bluetooth extension has none.</summary>
    private static string?[] PairingMethods(
        JsonElement device
    ) => device.TryGetProperty(Bluetooth, out var ble)
        ? ble
            .GetProperty("pairingMethods")
            .EnumerateArray()
            .Select(method => method.GetString())

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    [InlineData("nested")]
    public async Task PatchDevice_JustWorksKeySetToNull_Returns200(
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateJustWorksDeviceAsync(cancellationToken);

        // Act
        using var same = await SendAsync(
            HttpMethod.Patch,
            path,
            DeviceActor,
            NullJustWorksPatch(form),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
    }

    [Theory]
    [InlineData($$"""{"op":"remove","path":"{{JustWorks}}:key"}""", "mutability")]
    [InlineData($$"""{"op":"replace","path":"{{JustWorks}}:key","value":0}""", "invalidValue")]
    public async Task PatchDevice_RemoveOrNonNullJustWorksKey_Returns400(
        string operation,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateJustWorksDeviceAsync(cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Patch,
            path,
            DeviceActor,
            JustWorksPatch(operation),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            expected,
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"key":0}""")]
    [InlineData("""{"key":"null"}""")]
    public async Task PutDevice_JustWorksWithoutANullKey_Returns400InvalidValue(
        string invalid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateJustWorksDeviceAsync(cancellationToken);

        // Act
        using var failed = await SendAsync(
            HttpMethod.Put,
            path,
            DeviceActor,
            JustWorksDevice(invalid),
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

    // WHY: The contract is that the null key is returned but never assigned: the accepted null patches and the refused
    // writes together must neither advance the version nor change the returned null key.
    [Fact]
    public async Task WriteDevice_JustWorksKeyNullOrRefused_KeepsTheVersionAndTheNullKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateJustWorksDeviceAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, DeviceActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        foreach (var form in new[] { "add", "replace", "nested" })
        {
            using var same = await SendAsync(
                HttpMethod.Patch,
                path,
                DeviceActor,
                NullJustWorksPatch(form),
                cancellationToken);
        }

        foreach (var operation in new[]
            {
                $$"""{"op":"remove","path":"{{JustWorks}}:key"}""",
                $$"""{"op":"replace","path":"{{JustWorks}}:key","value":0}""",
            })
        {
            using var rejected = await SendAsync(
                HttpMethod.Patch,
                path,
                DeviceActor,
                JustWorksPatch(operation),
                cancellationToken);
        }

        foreach (var invalid in new[] { "{}", """{"key":0}""", """{"key":"null"}""" })
        {
            using var failed = await SendAsync(
                HttpMethod.Put,
                path,
                DeviceActor,
                JustWorksDevice(invalid),
                cancellationToken);
        }

        // Assert
        using var after = await SendAsync(HttpMethod.Get, path, DeviceActor, cancellationToken);
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
        using var read = await ReadAsync(after, cancellationToken);
        Assert.Equal(
            JsonValueKind.Null,
            read
                .RootElement
                .GetProperty(Bluetooth)
                .GetProperty(JustWorks)
                .GetProperty("key")
                .ValueKind);
    }

    [Fact]
    public async Task GetDevices_JustWorksKeyPresentFilter_FindsNoDeviceWithANullKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateJustWorksDeviceAsync(cancellationToken);
        var filter = Uri.EscapeDataString(JustWorks + ":key pr");

        // Act
        using var search = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&filter=" + filter,
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var page = await ReadAsync(search, cancellationToken);
        Assert.Empty(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Fact]
    public async Task GetDevices_SortedByTheNullJustWorksKey_ReturnsTheDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateJustWorksDeviceAsync(cancellationToken);

        // Act
        using var sorted = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&sortBy=" + Uri.EscapeDataString(JustWorks + ":key"),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, sorted.StatusCode);
        using var sortedPage = await ReadAsync(sorted, cancellationToken);
        var only = Assert.Single(
            sortedPage
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            path["Devices/".Length..],
            only
                .GetProperty("id")
                .GetString());
    }

    private static string JustWorksDevice(
        string methodBody
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{Bluetooth}}}"],"active":true,
         "{{{Bluetooth}}}":{"deviceMacAddress":"02:00:00:00:00:02","versionSupport":["5.4"],
         "pairingMethods":["{{{JustWorks}}}"],"{{{JustWorks}}}":{{{methodBody}}} }}
        """;

    private static string JustWorksPatch(
        string operation
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operation}}]}
        """;

    private static string NullJustWorksPatch(
        string form
    ) => form == "nested"
        ? $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","value":{"{{{Bluetooth}}}":{"{{{JustWorks}}}":{"key":null} } } }]}
        """
        : $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"{{{form}}}","path":"{{{JustWorks}}}:key","value":null}]}
        """;

    private async Task<string> CreateJustWorksDeviceAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateDeviceResourceAsync(
            "Devices",
            JustWorksDevice("""{"key":""" + """null}"""),
            cancellationToken);

        return "Devices/" + id;
    }

    private async Task<string> CreatePairingDeviceAsync(
        bool hasBluetooth,
        CancellationToken cancellationToken
    )
    {
        var device = hasBluetooth
            ? $$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{Bluetooth}}}"],"active":true,
             "{{{Bluetooth}}}":{"deviceMacAddress":"02:00:00:00:00:02","versionSupport":["5.4"],
             "pairingMethods":["{{{NoPairing}}}"]}}
            """
            : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device"],"active":true}""";

        using var created = await SendAsync(HttpMethod.Post, "Devices", "source-a", device, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);

        return "Devices/"
            + body
                .RootElement
                .GetProperty("id")
                .GetString();
    }
}
