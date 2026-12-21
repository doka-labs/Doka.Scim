namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PassKeyBleDevice = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{Bluetooth}}}"],"active":true,
         "{{{Bluetooth}}}":{"deviceMacAddress":"02:00:00:00:00:03","versionSupport":["5.4"],
         "pairingMethods":["{{{ScimSchemaUris.PairingPassKey}}}"],
         "{{{ScimSchemaUris.PairingPassKey}}}":{"key":42} }}
        """;

    [Fact]
    public async Task PostDevice_BleWithoutAnAddressMode_ReturnsTheServerDefault()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Devices",
            DeviceActor,
            PassKeyBleDevice,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);
        Assert.False(
            receipt
                .RootElement
                .GetProperty(Bluetooth)
                .GetProperty("isRandom")
                .GetBoolean());
    }

    [Fact]
    public async Task PostDevice_ExplicitNullAddressMode_StoresAndReturnsTheDefaultThatMeansNoValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cleared = PassKeyBleDevice.Replace(
            "\"deviceMacAddress\":",
            "\"isRandom\":null,\"deviceMacAddress\":",
            StringComparison.Ordinal);

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Devices", DeviceActor, cleared, cancellationToken);
        using var receipt = await ReadAsync(created, cancellationToken);
        using var read = await SendAsync(
            HttpMethod.Get,
            "Devices/"
            + receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.False(
            stored
                .RootElement
                .GetProperty(Bluetooth)
                .GetProperty("isRandom")
                .GetBoolean());
    }

    [Theory]
    [InlineData(":isRandom eq false", 1)]
    [InlineData(":isRandom pr", 1)]
    [InlineData(":isRandom eq true", 0)]
    [InlineData(":isRandom ne false", 0)]
    public async Task GetDevices_FilterOnTheDefaultedAddressMode_MatchesTheReturnedDefault(
        string filter,
        int matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateDeviceResourceAsync("Devices", PassKeyBleDevice, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&filter=" + Uri.EscapeDataString(Bluetooth + filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        var ids = page
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(item => item
                .GetProperty("id")
                .GetString())
            .ToArray();

        Assert.Equal(
            Enumerable
                .Repeat(id, matches)
                .ToArray(),
            ids);
    }
}
