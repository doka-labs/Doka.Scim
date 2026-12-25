using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Doka.Scim.Tests.Devices;

public sealed partial class ScimDeviceValueValidatorTests
{
    private const string PassKeyMethod = "urn:ietf:params:scim:schemas:extension:pairingPassKey:2.0:Device";
    private const string JustWorksMethod = "urn:ietf:params:scim:schemas:extension:pairingJustWorks:2.0:Device";

    private const string BleWithBothMethods = $$"""
        {"deviceMacAddress":"01:23:45:67:89:AB","versionSupport":["5.4"],
         "pairingMethods":["{{PassKeyMethod}}","{{JustWorksMethod}}"],
         "{{PassKeyMethod}}":{"key":42},"{{JustWorksMethod}}":{"key":null} }
        """;

    [Theory]
    [InlineData("-0")]
    [InlineData("0")]
    [InlineData("42")]
    [InlineData("999999")]
    public void FindInvalidPath_PassKeyIntegerTokenInRange_ReturnsNull(
        string token
    )
    {
        // Act
        var invalidPath = Check("pairingPassKey", "{\"key\":" + token + "}");

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("1000000")]
    [InlineData("-1")]
    [InlineData("42.0")]
    [InlineData("4.2e1")]
    [InlineData("\"000042\"")]
    [InlineData("null")]
    public void FindInvalidPath_PassKeyTokenOutOfRangeOrNotAnIntegerToken_ReturnsKeyPath(
        string token
    )
    {
        // Act
        var invalidPath = Check("pairingPassKey", "{\"key\":" + token + "}");

        // Assert
        Assert.Equal(PassKeyMethod + ":key", invalidPath);
    }

    [Theory]
    [InlineData(0, "000000")]
    [InlineData(42, "000042")]
    [InlineData(999999, "999999")]
    public void FormatPassKey_ValueInRange_ReturnsSixDigits(
        int value,
        string display
    )
    {
        // Act
        var text = ScimDeviceValueValidator.FormatPassKey(value);

        // Assert
        Assert.Equal(display, text);
    }

    [Fact]
    public void FormatPassKey_EveryPassKey_ReturnsReversibleSixDigitAsciiText()
    {
        // Act
        var irreversible = 0;
        for (var number = 0; number <= 999999; number++)
        {
            var text = ScimDeviceValueValidator.FormatPassKey(number);
            if (text.Length != 6
                || text
                    .AsSpan()
                    .ContainsAnyExceptInRange('0', '9')
                || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var decoded)
                || decoded != number)
            {
                irreversible++;
            }
        }

        // Assert
        Assert.Equal(0, irreversible);
    }

    [Fact]
    public void FindInvalidPath_JustWorksKeyExplicitlyNull_ReturnsNull()
    {
        // Act
        var invalidPath = Check("pairingJustWorks", "{\"kEY\":null}");

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"key\":\"null\"}")]
    [InlineData("{\"key\":\"\"}")]
    [InlineData("{\"key\":1}")]
    [InlineData("{\"key\":false}")]
    [InlineData("{\"key\":{}}")]
    [InlineData("{\"key\":[]}")]
    [InlineData("{\"key\":0}")]
    public void FindInvalidPath_JustWorksKeyMissingOrNotNull_ReturnsKeyPath(
        string json
    )
    {
        // Act
        var invalidPath = Check("pairingJustWorks", json);

        // Assert
        Assert.Equal(JustWorksMethod + ":key", invalidPath);
    }

    [Theory]
    [InlineData("50:32:5f:FF:fe:E7:67:28")]
    [InlineData("ff:ff:ff:ff:ff:ff:ff:ff")]
    public void FindInvalidPath_ZigbeeAddressWithEightFullOctets_ReturnsNull(
        string address
    )
    {
        // Act
        var invalidPath = Check("zigbee", JsonSerializer.Serialize(new { deviceEui64Address = address }));

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("11:22:33:44:55:66")]
    [InlineData("50325FFFFEE76728")]
    [InlineData("50:32:5f:FF:fe:E7:67")]
    [InlineData("50:32:5f:FF:fe:E7:67:28:01")]
    [InlineData("50-32-5f-FF-fe-E7-67-28")]
    [InlineData("0:32:5f:FF:fe:E7:67:28")]
    [InlineData("0g:32:5f:FF:fe:E7:67:28")]
    [InlineData(" 50:32:5f:FF:fe:E7:67:28")]
    [InlineData("50:32:5f:FF:fe:E7:67:28 ")]
    [InlineData("50:32:5f:FF:fe:E7:67:28\n")]
    public void FindInvalidPath_ZigbeeAddressInOtherForm_ReturnsAddressPath(
        string address
    )
    {
        // Act
        var invalidPath = Check("zigbee", JsonSerializer.Serialize(new { deviceEui64Address = address }));

        // Assert
        Assert.Equal(ExtensionId("zigbee") + ":deviceEui64Address", invalidPath);
    }

    [Theory]
    [InlineData("c0:00:00:00:00:01", false)]
    [InlineData("ff:ff:ff:ff:ff:fe", false)]
    [InlineData("40:00:01:00:00:00", true)]
    [InlineData("7f:ff:fe:ff:ff:ff", true)]
    public void FindInvalidPath_RandomBluetoothAddressMatchingEffectiveIrk_ReturnsNull(
        string address,
        bool hasIrk
    )
    {
        // Act
        var invalidPath = Check("ble", RandomAddressPayload(address, hasIrk));

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("01:23:45:67:89:AB", false)]
    [InlineData("01:23:45:67:89:AB", true)]
    [InlineData("80:01:02:03:04:05", false)]
    [InlineData("80:01:02:03:04:05", true)]
    [InlineData("c0:00:00:00:00:00", false)]
    [InlineData("ff:ff:ff:ff:ff:ff", false)]
    [InlineData("c0:00:00:00:00:01", true)]
    [InlineData("40:00:00:ab:cd:ef", true)]
    [InlineData("7f:ff:ff:ab:cd:ef", true)]
    [InlineData("40:00:01:00:00:00", false)]
    public void FindInvalidPath_RandomBluetoothAddressOfOtherClassOrRandomBits_ReturnsAddressPath(
        string address,
        bool hasIrk
    )
    {
        // Act
        var invalidPath = Check("ble", RandomAddressPayload(address, hasIrk));

        // Assert
        Assert.Equal(ExtensionId("ble") + ":deviceMacAddress", invalidPath);
    }

    [Fact]
    public void FindInvalidPath_BluetoothMethodsWithMatchingCredentialObjects_ReturnsNull()
    {
        // Act
        var invalidPath = Check("ble", BleWithBothMethods);

        // Assert
        Assert.Null(invalidPath);
    }

    [Fact]
    public void FindInvalidPath_BluetoothMethodCredentialWithoutKey_ReturnsKeyPathOfThatMethod()
    {
        // Arrange
        var missing = BleWithBothMethods.Replace("\"key\":null", "", StringComparison.Ordinal);

        // Act
        var invalidPath = Check("ble", missing);

        // Assert
        Assert.Equal(JustWorksMethod + ":key", invalidPath);
    }

    [Fact]
    public void FindInvalidPath_BluetoothCredentialObjectWithoutDeclaredMethod_ReturnsThatMethod()
    {
        // Arrange
        var orphan = BleWithBothMethods.Replace(",\"" + JustWorksMethod + "\"]", "]", StringComparison.Ordinal);

        // Act
        var invalidPath = Check("ble", orphan);

        // Assert
        Assert.Equal(JustWorksMethod, invalidPath);
    }

    [Fact]
    public void FindInvalidPath_BluetoothIrkWithSeparateBroadcastAddress_ReturnsBroadcastAddressPath()
    {
        // Arrange
        var irkConflict = BleWithBothMethods.Replace(
            "\"versionSupport\"",
            "\"irk\":\"secret\",\"isRandom\":true,"
            + "\"separateBroadcastAddress\":[\"01:02:03:04:05:06\"],\"versionSupport\"",
            StringComparison.Ordinal);

        // Act
        var invalidPath = Check("ble", irkConflict);

        // Assert
        Assert.Equal(ExtensionId("ble") + ":separateBroadcastAddress", invalidPath);
    }

    private static string RandomAddressPayload(
        string address,
        bool hasIrk
    ) => $$"""
        {"isRandom":true,"deviceMacAddress":"{{address}}","versionSupport":["5.4"],
         "pairingMethods":["urn:ietf:params:scim:schemas:extension:pairingNull:2.0:Device"],
         "irk":{{(hasIrk ? "\"test-key\"" : "null")}}}
        """;

    private static string ExtensionId(
        string token
    ) => $"urn:ietf:params:scim:schemas:extension:{token}:2.0:Device";

    private static string? Check(
        string token,
        string json
    )
    {
        using var document = JsonDocument.Parse(json);
        var schema = ScimDeviceSchemas.All.Single(s => s.Id == ExtensionId(token));

        return ScimDeviceValueValidator.FindInvalidPath(schema, document.RootElement);
    }
}
