namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceGrantsSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_PeerWithoutAGrant_Throws404AndKeepsTheDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => device.Service.DeleteAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        await AssertKeptAsync(device, cancellationToken);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_PeerWithReadReplaceAndPatchButNoDeleteGrant_Throws404AndKeepsTheDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);
        _ = await device.GrantAsync(
            ScimDeviceDelegatedOperations.Read
            | ScimDeviceDelegatedOperations.Replace
            | ScimDeviceDelegatedOperations.Patch,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => device.Service.DeleteAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        await AssertKeptAsync(device, cancellationToken);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_PeerAllowedToLearnOfDenialsWithoutADeleteGrant_Throws403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);
        _ = await device.GrantReadAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => device.Service.DeleteAsync(
            ScimDeviceGrantsValues.DelegatedDevice.KnownOnly,
            device.Type,
            device.Id,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_PeerWithADeleteGrant_RemovesTheDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);
        _ = await device.GrantAsync(ScimDeviceDelegatedOperations.Delete, cancellationToken);

        // Act
        await device.Service.DeleteAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            null,
            cancellationToken);

        // Assert
        Assert.Null(
            await device.Service.GetAsync(
                ScimDeviceGrantsValues.DelegatedDevice.Owner,
                device.Type,
                device.Id,
                cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_Creator_RemovesTheDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);

        // Act
        await device.Service.DeleteAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Owner,
            device.Type,
            device.Id,
            null,
            cancellationToken);

        // Assert
        Assert.Null(
            await device.Service.GetAsync(
                ScimDeviceGrantsValues.DelegatedDevice.Owner,
                device.Type,
                device.Id,
                cancellationToken));
    }

    private static async Task AssertKeptAsync(
        DelegatedDevice device,
        CancellationToken cancellationToken
    )
    {
        var stored = await device.Service.GetAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Owner,
            device.Type,
            device.Id,
            cancellationToken);

        Assert.Equal(device.Revision, stored?.Revision);
    }
}
