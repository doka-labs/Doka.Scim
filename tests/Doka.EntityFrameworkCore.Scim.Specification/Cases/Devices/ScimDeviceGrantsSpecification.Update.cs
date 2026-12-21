using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceGrantsSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PeerWithOnlyAReadGrant_Throws404AndKeepsTheDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);
        _ = await device.GrantReadAsync(cancellationToken);
        var operations = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                 "Operations":[{"op":"replace","path":"active","value":false}]}
                """u8.ToArray(),
            device.Type);

        // Act
        var failure = await Record.ExceptionAsync(() => device.Service.PatchAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            operations,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        await AssertKeptAsync(device, cancellationToken);
    }
}
