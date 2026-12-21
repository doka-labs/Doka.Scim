using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimManufacturerPolicyLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Manufacturer policies of Bluetooth and DPP devices on the engine of the test application.</summary>
public abstract partial class ScimManufacturerSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimManufacturerSpecification(
        TServer server
    ) : base(server) { }

    private static object Rename => new
    {
        op = "replace",
        path = "displayName",
        value = "renamed",
    };

    private static object Advertise => new
    {
        op = "add",
        path = Lab.Ble + ":separateBroadcastAddress",
        value = Lab.AdvertisingAddresses,
    };

    private static object ReplaceAddress => new
    {
        op = "replace",
        path = Lab.Ble + ":deviceMacAddress",
        value = "c0:00:00:00:00:01",
    };

    private static object RemoveKey => new
    {
        op = "remove",
        path = Lab.Ble + ":irk",
    };

    private static object AddKey => new
    {
        op = "add",
        path = Lab.Ble + ":irk",
        value = Lab.Irk,
    };

    [Theory]
    [DatabaseLines]
    public async Task Post_PublicAddressMarkedRandom_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth("02:01:02:03:04:05", true),
            source: Lab.TypedSource);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "invalidValue"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_ResolvablePrivateAddressWithItsIrk_Returns201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk),
            source: Lab.TypedSource);

        // Assert
        Assert.Equal(HttpStatusCode.Created, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_OrdinaryFieldOfAResolvableDevice_Returns200(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);

        // Act
        var reply = await lab.PatchAsync(rpa, Lab.TypedSource, Rename);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_SeparateBroadcastWhileTheIrkStays_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);

        // Act
        var reply = await lab.PatchAsync(rpa, Lab.TypedSource, Advertise);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "invalidValue"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_SeparateBroadcastWhileTheIrkStays_KeepsTheDeviceUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);
        var before = await lab.ReadAsync(Lab.TypedScope, rpa);

        // Act
        await lab.PatchAsync(rpa, Lab.TypedSource, Advertise);

        // Assert
        var after = await lab.ReadAsync(Lab.TypedScope, rpa);
        var ble = after.Resource.GetProperty(Lab.Ble);
        Assert.Equal(before.Revision, after.Revision);
        Assert.False(ble.TryGetProperty("separateBroadcastAddress", out _));
        Assert.False(ble.TryGetProperty("irk", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_AddressReplacedWhileTheIrkStays_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);

        // Act
        var reply = await lab.PatchAsync(rpa, Lab.TypedSource, ReplaceAddress);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "invalidValue"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_IrkRemovedAlone_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);

        // Act
        var reply = await lab.PatchAsync(rpa, Lab.TypedSource, RemoveKey);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "invalidValue"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_IrkRemovedWithAPublicAddressAndASeparateBroadcast_Returns200(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);

        // Act
        var reply = await lab.PatchAsync(rpa, Lab.TypedSource, RemoveKey, ReplaceAddress, Advertise);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_IrkRemovedWithAPublicAddressAndASeparateBroadcast_StoresTheBroadcastAddresses(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);

        // Act
        await lab.PatchAsync(rpa, Lab.TypedSource, RemoveKey, ReplaceAddress, Advertise);

        // Assert
        var device = await lab.ReadAsync(Lab.TypedScope, rpa);
        var addresses = device
            .Resource
            .GetProperty(Lab.Ble)
            .GetProperty("separateBroadcastAddress")
            .EnumerateArray()
            .Select(item => item.GetString())
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(Lab.AdvertisingAddresses, addresses);
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_IrkAddedToAPublicAddress_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);
        await lab.PatchAsync(rpa, Lab.TypedSource, RemoveKey, ReplaceAddress, Advertise);

        // Act
        var reply = await lab.PatchAsync(rpa, Lab.TypedSource, AddKey);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "invalidValue"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Responses_ResolvableDeviceLifecycle_NeverCarryTheIrk(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        // WHY: Every step of the lifecycle answers with a body that must hide the key, so the steps run in order.
        var rpa = await lab.CreateAsync("rpa", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.PatchAsync(rpa, Lab.TypedSource, Rename);
        await lab.PatchAsync(rpa, Lab.TypedSource, Advertise);
        await lab.PatchAsync(rpa, Lab.TypedSource, ReplaceAddress);
        await lab.PatchAsync(rpa, Lab.TypedSource, RemoveKey);
        await lab.PatchAsync(rpa, Lab.TypedSource, RemoveKey, ReplaceAddress, Advertise);
        await lab.PatchAsync(rpa, Lab.TypedSource, AddKey);
        await lab.SendAsync(HttpMethod.Get, id: rpa, source: Lab.TypedSource);

        // Assert
        Assert.All(lab.Wires, wire => Assert.DoesNotContain(Lab.Irk, wire, StringComparison.OrdinalIgnoreCase));
    }
}
