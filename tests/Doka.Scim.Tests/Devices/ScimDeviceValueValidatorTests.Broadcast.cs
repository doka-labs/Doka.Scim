namespace Doka.Scim.Tests.Devices;

public sealed partial class ScimDeviceValueValidatorTests
{
    [Fact]
    public void FindInvalidPath_SeparateBroadcastAddressesOfAPublicAddress_ReturnsNull()
    {
        // Arrange
        var broadcast = BleWithBothMethods.Replace(
            "\"versionSupport\"",
            "\"separateBroadcastAddress\":[\"01:02:03:04:05:06\",\"0a:0b:0c:0d:0e:0f\"],\"versionSupport\"",
            StringComparison.Ordinal);

        // Act
        var invalidPath = Check("ble", broadcast);

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("\"01:02:03:04:05:06\"")]
    [InlineData("[\"01:02:03:04:05\"]")]
    [InlineData("[\"01-02-03-04-05-06\"]")]
    [InlineData("[\"01:02:03:04:05:GG\"]")]
    public void FindInvalidPath_SeparateBroadcastAddressNotInTheAddressForm_ReturnsBroadcastAddressPath(
        string addresses
    )
    {
        // Arrange
        var broadcast = BleWithBothMethods.Replace(
            "\"versionSupport\"",
            "\"separateBroadcastAddress\":" + addresses + ",\"versionSupport\"",
            StringComparison.Ordinal);

        // Act
        var invalidPath = Check("ble", broadcast);

        // Assert
        Assert.Equal(ExtensionId("ble") + ":separateBroadcastAddress", invalidPath);
    }
}
