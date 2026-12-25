namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceStorageSpecification<TServer>
{
    private const string NullKey = """{"key":null}""";

    private static (string Method, string? Values) PassKey => (ScimSchemaUris.PairingPassKey, """{"key":42}""");

    private static (string Method, string? Values) OutOfBand => (ScimSchemaUris.PairingOob,
        """{"key":"AbC","randomNumber":7,"confirmationNumber":9}""");

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_JustWorksMethod_ReadsBackTheNullKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);

        // Act
        var id = await lab.ArrangeAsync(
            ScimDeviceStorageLab.Device,
            BleDevice(1, (ScimSchemaUris.PairingJustWorks, NullKey)));

        // Assert
        var method = (await ReadBleAsync(lab, id)).GetProperty(ScimSchemaUris.PairingJustWorks);
        Assert.Equal(
            JsonValueKind.Null,
            method.GetProperty("key")
                .ValueKind);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_NullPairingMethod_ReadsBackTheMethodWithoutAKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);

        // Act
        var id = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, BleDevice(1, (ScimSchemaUris.PairingNull, null)));

        // Assert
        var ble = await ReadBleAsync(lab, id);
        Assert.Equal([ScimSchemaUris.PairingNull], MethodsOf(ble));
        Assert.False(ble.TryGetProperty(ScimSchemaUris.PairingJustWorks, out _));
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(42)]
    [DatabaseLines(999999)]
    public async Task CreateAsync_PassKey_ReadsBackTheExactNumber(
        int databaseLevel,
        int efLevel,
        int key
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);

        // Act
        var id = await lab.ArrangeAsync(
            ScimDeviceStorageLab.Device,
            BleDevice(1, (ScimSchemaUris.PairingPassKey, KeyOf(key))));

        // Assert
        Assert.Equal(
            key,
            (await ReadBleAsync(lab, id))
            .GetProperty(ScimSchemaUris.PairingPassKey)
            .GetProperty("key")
            .GetInt32());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ThreePairingMethods_ReadsBackEveryMethodWithItsValues(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);

        // Act
        var id = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ThreeMethods());

        // Assert
        var ble = await ReadBleAsync(lab, id);
        Assert.Equal(
            Sorted(ScimSchemaUris.PairingJustWorks, ScimSchemaUris.PairingPassKey, ScimSchemaUris.PairingOob),
            MethodsOf(ble));

        Assert.Equal(
            JsonValueKind.Null,
            ble
                .GetProperty(ScimSchemaUris.PairingJustWorks)
                .GetProperty("key")
                .ValueKind);

        AssertPassKeyAndOob(ble);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_OnePairingMethodLeftOut_KeepsTheOtherMethods(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var id = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ThreeMethods());

        // Act
        await lab.ReplaceAsync(ScimDeviceStorageLab.Device, id, BleDevice(1, PassKey, OutOfBand));

        // Assert
        var ble = await ReadBleAsync(lab, id);
        Assert.Equal(Sorted(ScimSchemaUris.PairingPassKey, ScimSchemaUris.PairingOob), MethodsOf(ble));
        Assert.False(ble.TryGetProperty(ScimSchemaUris.PairingJustWorks, out _));
        AssertPassKeyAndOob(ble);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PassKeyMethodDeselected_EndsItsStoredKeyAndKeepsTheOtherMethods(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var id = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ThreeMethods());
        var sealedKeys = await lab.CountAsync<ScimDeviceCredentialRecord>();

        // Act
        await lab.PatchAsync(ScimDeviceStorageLab.Device, id, Deselect(ScimSchemaUris.PairingPassKey));

        // Assert
        var ble = await ReadBleAsync(lab, id);
        Assert.Equal(Sorted(ScimSchemaUris.PairingJustWorks, ScimSchemaUris.PairingOob), MethodsOf(ble));
        Assert.False(ble.TryGetProperty(ScimSchemaUris.PairingPassKey, out _));
        Assert.Equal(sealedKeys - 1, await lab.CountAsync<ScimDeviceCredentialRecord>());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_DeselectedMethodSelectedAgainWithoutData_Throws400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var id = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ThreeMethods());
        await lab.PatchAsync(ScimDeviceStorageLab.Device, id, Deselect(ScimSchemaUris.PairingPassKey));

        // Act
        var failure = await Record.ExceptionAsync(() => lab.PatchAsync(
            ScimDeviceStorageLab.Device,
            id,
            $$"""
            {"op":"add","path":"{{ScimSchemaUris.Ble}}:pairingMethods",
             "value":["{{ScimSchemaUris.PairingPassKey}}"]}
            """));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    private static string Deselect(
        string method
    ) => $$"""{"op":"remove","path":"{{ScimSchemaUris.Ble}}:pairingMethods[value eq \"{{method}}\"]"}""";

    private static string KeyOf(
        int key
    ) => "{\"key\":" + key.ToString(CultureInfo.InvariantCulture) + "}";

    private static string ThreeMethods()
        => BleDevice(1, (ScimSchemaUris.PairingJustWorks, NullKey), PassKey, OutOfBand);

    /// <summary>Builds a device with these pairing methods; a method without values has no object.</summary>
    private static string BleDevice(
        int address,
        params (string Method, string? Values)[] methods
    )
    {
        var names = string.Join(',', methods.Select(item => "\"" + item.Method + "\""));
        var values = string.Concat(
            methods
                .Where(item => item.Values is not null)
                .Select(item => ",\"" + item.Method + "\":" + item.Values));

        var mac = "02:00:00:00:00:" + address.ToString("X2", CultureInfo.InvariantCulture);

        return $$$"""
            {"schemas":["{{{ScimSchemaUris.Device}}}","{{{ScimSchemaUris.Ble}}}"],"active":true,
             "{{{ScimSchemaUris.Ble}}}":{"deviceMacAddress":"{{{mac}}}","versionSupport":["5.4"],
             "pairingMethods":[{{{names}}}]{{{values}}} } }
            """;
    }

    private static async Task<JsonElement> ReadBleAsync(
        ScimDeviceStorageLab lab,
        string id
    ) => (await lab.ReadAsync(ScimDeviceStorageLab.Device, id)).Resource.GetProperty(ScimSchemaUris.Ble);

    private static string[] MethodsOf(
        JsonElement ble
    ) => ble
        .GetProperty("pairingMethods")
        .EnumerateArray()
        .Select(item => item.GetString() ?? string.Empty)
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static void AssertPassKeyAndOob(
        JsonElement ble
    )
    {
        Assert.Equal(
            42,
            ble
                .GetProperty(ScimSchemaUris.PairingPassKey)
                .GetProperty("key")
                .GetInt32());

        var oob = ble.GetProperty(ScimSchemaUris.PairingOob);
        Assert.Equal(
            ("AbC", 7, 9),
            (oob
                .GetProperty("key")
                .GetString(), oob
                .GetProperty("randomNumber")
                .GetInt32(), oob
                .GetProperty("confirmationNumber")
                .GetInt32()));
    }
}
