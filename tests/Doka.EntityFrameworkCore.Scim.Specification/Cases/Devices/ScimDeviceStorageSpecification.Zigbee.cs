namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceStorageSpecification<TServer>
{
    private const string ZigbeeAddress = ScimSchemaUris.Zigbee + ":deviceEui64Address";
    private const string HighAddress = "FF:12:4B:00:AB:CD:EF:01";
    private const string LowAddress = "00:12:4B:00:AB:CD:EF:01";

    [Theory]
    [DatabaseLines(HighAddress)]
    [DatabaseLines(LowAddress)]
    public async Task CreateAsync_ZigbeeAddressWithTheHighestBit_ReadsBackUnchanged(
        int databaseLevel,
        int efLevel,
        string address
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);

        // Act
        var id = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(address));

        // Assert
        Assert.Equal(
            address,
            (await lab.ReadAsync(ScimDeviceStorageLab.Device, id))
            .Resource
            .GetProperty(ScimSchemaUris.Zigbee)
            .GetProperty("deviceEui64Address")
            .GetString());
    }

    [Theory]
    [DatabaseLines("eq \"ff:12:4b:00:ab:cd:ef:01\"")]
    [DatabaseLines("sw \"ff:12\"")]
    [DatabaseLines("co \"ff:12:4b\"")]
    public async Task SearchAsync_ZigbeeAddressSharedByTwoDevices_FindsBothInAnotherCase(
        int databaseLevel,
        int efLevel,
        string comparison
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(HighAddress));
        var second = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(HighAddress));
        await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(LowAddress));

        // Act
        var found = await lab.FindAsync(ScimDeviceStorageLab.Device, ZigbeeAddress + " " + comparison);

        // Assert
        Assert.Equal(Sorted(first, second), found);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_EndOfAZigbeeAddressInAnotherCase_FindsEveryDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(HighAddress));
        var second = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(LowAddress));

        // Act
        var found = await lab.FindAsync(ScimDeviceStorageLab.Device, ZigbeeAddress + " ew \"cd:ef:01\"");

        // Assert
        Assert.Equal(Sorted(first, second), found);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByZigbeeAddress_PagesTheLowAddressFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var high = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(HighAddress));
        var low = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, ZigbeeDevice(LowAddress));

        // Act
        var walked = await lab.WalkAsync(ScimDeviceStorageLab.Device, ZigbeeAddress);

        // Assert
        Assert.Equal([low, high], walked);
    }

    private static string ZigbeeDevice(
        string address
    ) => $$$"""
        {"schemas":["{{{ScimSchemaUris.Device}}}","{{{ScimSchemaUris.Zigbee}}}"],"active":true,
         "{{{ScimSchemaUris.Zigbee}}}":{"deviceEui64Address":"{{{address}}}","versionSupport":["3.0"]}}
        """;
}
