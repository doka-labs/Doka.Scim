using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Device deletes over the service, HTTP, bulk and asynchronous requests withdraw the network contribution of the
/// deleting source locally, inside a shared transaction, or through a network backend.
/// </summary>
public abstract partial class ScimDeviceDeleteTransportSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimDeviceDeleteTransportSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines("local", "service")]
    [DatabaseLines("local", "http")]
    [DatabaseLines("local", "bulk")]
    [DatabaseLines("local", "async")]
    [DatabaseLines("shared", "service")]
    [DatabaseLines("shared", "http")]
    [DatabaseLines("shared", "bulk")]
    [DatabaseLines("shared", "async")]
    [DatabaseLines("backend", "service")]
    [DatabaseLines("backend", "http")]
    [DatabaseLines("backend", "bulk")]
    [DatabaseLines("backend", "async")]
    public async Task Delete_DeviceOverTheTransport_RemovesTheDevice(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);

        // Act
        await lab.DeleteAsync(mode, transport, id);

        // Assert
        using var read = await lab.Client.GetAsync(new Uri("Devices/" + id, UriKind.Relative), cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
    }

    [Theory]
    [DatabaseLines("local", "service", "device-local-withdrawal")]
    [DatabaseLines("local", "http", "device-local-withdrawal")]
    [DatabaseLines("local", "bulk", "device-local-withdrawal")]
    [DatabaseLines("local", "async", "device-local-withdrawal")]
    [DatabaseLines("shared", "service", "device-local-withdrawal")]
    [DatabaseLines("shared", "http", "device-local-withdrawal")]
    [DatabaseLines("shared", "bulk", "device-local-withdrawal")]
    [DatabaseLines("shared", "async", "device-local-withdrawal")]
    [DatabaseLines("backend", "service", "device-pending-withdrawal")]
    [DatabaseLines("backend", "http", "device-pending-withdrawal")]
    [DatabaseLines("backend", "bulk", "device-pending-withdrawal")]
    [DatabaseLines("backend", "async", "device-pending-withdrawal")]
    public async Task Delete_DeviceOverTheTransport_JournalsTheWithdrawalOfTheOwnContribution(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport,
        string kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);

        // Act
        await lab.DeleteAsync(mode, transport, id);

        // Assert
        var journal = await lab.ReadJournalAsync(mode, id);
        var deleted = Assert.Single(journal.Entries, item => item.Operation == "delete");
        Assert.Contains(deleted.Mappings, link => link.Kind == kind && link.BindingRevision == 3);
    }

    [Theory]
    [DatabaseLines("local", "service")]
    [DatabaseLines("local", "http")]
    [DatabaseLines("local", "bulk")]
    [DatabaseLines("local", "async")]
    [DatabaseLines("shared", "service")]
    [DatabaseLines("shared", "http")]
    [DatabaseLines("shared", "bulk")]
    [DatabaseLines("shared", "async")]
    public async Task Delete_DeviceWithdrawnInTheHost_KeepsOnlyTheContributionsOfOtherOwners(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);

        // Act
        await lab.DeleteAsync(mode, transport, id);

        // Assert
        Assert.Equal(["manual", "other-source"], await lab.ReadOwnersAsync(id));
    }

    [Theory]
    [DatabaseLines("backend", "service")]
    [DatabaseLines("backend", "http")]
    [DatabaseLines("backend", "bulk")]
    [DatabaseLines("backend", "async")]
    public async Task Delete_DeviceWithdrawnByTheBackend_KeepsEveryContributionUntilTheDispatch(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);

        // Act
        await lab.DeleteAsync(mode, transport, id);

        // Assert
        Assert.Equal(3, (await lab.ReadOwnersAsync(id)).Length);
    }

    [Theory]
    [DatabaseLines("backend", "service")]
    [DatabaseLines("backend", "http")]
    [DatabaseLines("backend", "bulk")]
    [DatabaseLines("backend", "async")]
    public async Task DispatchAsync_BackendWithdrawalOfTheDeletedDevice_ConfirmsOneDelivery(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);
        await lab.DeleteAsync(mode, transport, id);

        // Act
        await lab.SettleDeliveriesAsync();

        // Assert
        Assert.Equal([ScimDeliveryState.Confirmed], await lab.ReadDeliveryStatesAsync());
    }

    [Theory]
    [DatabaseLines("backend", "service")]
    [DatabaseLines("backend", "http")]
    [DatabaseLines("backend", "bulk")]
    [DatabaseLines("backend", "async")]
    public async Task DispatchAsync_BackendWithdrawalOfTheDeletedDevice_KeepsOnlyTheContributionsOfOtherOwners(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);
        await lab.DeleteAsync(mode, transport, id);

        // Act
        await lab.SettleDeliveriesAsync();

        // Assert
        Assert.Equal(["manual", "other-source"], await lab.ReadOwnersAsync(id));
    }

    [Theory]
    [DatabaseLines("local", "http")]
    [DatabaseLines("shared", "http")]
    [DatabaseLines("backend", "http")]
    public async Task Delete_DeviceOverHttp_Returns204(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);

        // Act
        var deletion = await lab.DeleteAsync(mode, transport, id);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deletion.Status);
    }

    [Theory]
    [DatabaseLines("local", "bulk")]
    [DatabaseLines("shared", "bulk")]
    [DatabaseLines("backend", "bulk")]
    public async Task Delete_DeviceInABulk_Returns200WithA204Operation(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);

        // Act
        var deletion = await lab.DeleteAsync(mode, transport, id);

        // Assert
        Assert.Equal(HttpStatusCode.OK, deletion.Status);
        Assert.Equal("204", deletion.OperationStatus);
    }

    [Theory]
    [DatabaseLines("local", "async")]
    [DatabaseLines("shared", "async")]
    [DatabaseLines("backend", "async")]
    public async Task Delete_DeviceAsynchronously_Returns202AndASignedCompletionOf204(
        int databaseLevel,
        int efLevel,
        string mode,
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, cancellationToken);
        lab.UseCredential(mode);
        var id = await lab.CreateDeviceAsync(mode);

        // Act
        var deletion = await lab.DeleteAsync(mode, transport, id);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, deletion.Status);
        Assert.Equal(HttpStatusCode.OK, deletion.ResultStatus);
        var completion = Assert.IsType<JsonElement>(deletion.Completion);
        Assert.Equal(
            deletion.Txn,
            completion
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            "204",
            completion
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }
}
