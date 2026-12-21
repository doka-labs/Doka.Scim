using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimManufacturerPolicyLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManufacturerSpecification<TServer>
{
    private const string ResolvableAddress = "42:00:00:9F:7F:AA";

    [Theory]
    [DatabaseLines]
    public async Task Post_SameAddressAndIrkInAnotherTenant_Returns201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("resolvable", Lab.Bluetooth(ResolvableAddress, true, Lab.Irk));

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth(ResolvableAddress, true, Lab.Irk),
            tenant: Lab.OtherTenant);

        // Assert
        Assert.Equal(HttpStatusCode.Created, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_SameAddressAndIrkInTheSameTenant_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("resolvable", Lab.Bluetooth(ResolvableAddress, true, Lab.Irk), source: "first");
        await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(ResolvableAddress, true, Lab.Irk), tenant: Lab.OtherTenant);

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(ResolvableAddress, true, Lab.Irk));

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Put_AddressOfAnotherDeviceInAnotherCase_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth(Lab.Mac));
        await lab.CreateAsync("two", Lab.Bluetooth(MovedAddress));

        // Act
        var reply = await lab.SendAsync(HttpMethod.Put, Lab.Bluetooth(Lab.Mac.ToLowerInvariant()), lab.IdOf("two"));

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }
}
