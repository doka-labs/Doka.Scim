using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceGrantsSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimDeviceGrantsSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_PeerWithoutAGrant_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);

        // Act
        var resource = await device.Service.GetAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            cancellationToken);

        // Assert
        Assert.Null(resource);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_PeerAllowedToLearnOfDenialsWithoutAGrant_Throws403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => device.Service.GetAsync(
            ScimDeviceGrantsValues.DelegatedDevice.KnownOnly,
            device.Type,
            device.Id,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_PeerAllowedToLearnOfDenialsForAnUnknownId_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);

        // Act
        var resource = await device.Service.GetAsync(
            ScimDeviceGrantsValues.DelegatedDevice.KnownOnly,
            device.Type,
            "unknown",
            cancellationToken);

        // Assert
        Assert.Null(resource);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_PeerOfAnotherTenantAllowedToLearnOfDenials_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);

        // Act
        var resource = await device.Service.GetAsync(
            new ScimProvisioningScope("foreign", "idp", "peer", discloseObjectDenial: true),
            device.Type,
            device.Id,
            cancellationToken);

        // Assert
        Assert.Null(resource);
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_ReadGrantOfTheCreator_LetsThePeerReadTheUnchangedRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);

        // Act
        await device.GrantReadAsync(cancellationToken);

        // Assert
        var allowed = await device.Service.GetAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            cancellationToken);

        Assert.Equal(device.Revision, allowed?.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ActorOfAnotherSourceWithTheGrantedName_ReturnsNothing(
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
        var resource = await device.Service.GetAsync(
            new ScimProvisioningScope("tenant", "other", "peer"),
            device.Type,
            device.Id,
            cancellationToken);

        // Assert
        Assert.Null(resource);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_PeerWithOnlyAReadGrant_Throws404(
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
        var failure = await Record.ExceptionAsync(() => device.Service.ReplaceAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            device.Input,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_GrantByAPeerThatIsNotTheCreator_IsRejected(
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
        var failure = await Record.ExceptionAsync(() => device.Grants.ChangeAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            "another",
            ScimDeviceDelegatedOperations.Read,
            false,
            0,
            "ticket-456",
            "v1",
            cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_RevocationByTheCreator_IssuesALaterGrantRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);
        var first = await device.GrantReadAsync(cancellationToken);

        // Act
        var next = await device.RevokeAsync(first, cancellationToken);

        // Assert
        Assert.True(next > first);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_PeerAfterTheRevocation_ReturnsNothingAndTheResourceKeepsItsRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var device = await DelegatedDevice.StartAsync(database, cancellationToken);
        var first = await device.GrantReadAsync(cancellationToken);
        await device.RevokeAsync(first, cancellationToken);

        // Act
        var resource = await device.Service.GetAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Peer,
            device.Type,
            device.Id,
            cancellationToken);

        // Assert
        Assert.Null(resource);
        var stored = await device.Service.GetAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Owner,
            device.Type,
            device.Id,
            cancellationToken);

        Assert.Equal(device.Revision, stored?.Revision);
    }

    /// <summary>
    /// A device created by its owner in a store whose grant authority lets only the creator delegate access.
    /// </summary>
    private sealed class DelegatedDevice : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly AsyncServiceScope _lifetime;
        private readonly ServiceProvider _provider;

        private DelegatedDevice(
            DbConnection connection,
            ServiceProvider provider
        )
        {
            _connection = connection;
            _provider = provider;
            _lifetime = provider.CreateAsyncScope();
            Service = _lifetime.ServiceProvider.GetRequiredService<IScimResourceService>();
            Grants = _lifetime.ServiceProvider.GetRequiredService<ScimDeviceAdministration<Host>>();
            Input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { Type.BaseSchema.Id },
                        active = true,
                    }),
                Type);
        }

        internal ScimResourceTypeDefinition Type { get; } = ScimDeviceResourceTypes.Device;

        internal IScimResourceService Service { get; }

        internal ScimDeviceAdministration<Host> Grants { get; }

        internal ScimResourceInput Input { get; }

        internal string Id { get; private set; } = "";

        internal long Revision { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await _lifetime.DisposeAsync();
            await _provider.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<DelegatedDevice> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            // WHY: The options callback is kept by the service registration; it binds the method of the database and
            // the connection the fixture owns until its provider is disposed.
            Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(cancellationToken);
            var services = new ServiceCollection()
                .AddDbContext<Host>(options => useHost(options, connection))
                .AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing())
                .AddScimResourceStore<Host>();

            services.AddSingleton<IScimDeviceGrantAuthority, CreatorAuthority>();
            var device = new DelegatedDevice(connection, services.BuildServiceProvider());
            await device
                ._lifetime
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(cancellationToken);

            var created = await device.Service.CreateAsync(
                ScimDeviceGrantsValues.DelegatedDevice.Owner,
                device.Type,
                device.Input,
                cancellationToken);

            device.Id = Assert.IsType<string>(
                created
                    .Resource
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);

            device.Revision = created.Revision;

            return device;
        }

        /// <summary>Lets the creator delegate read access to the peer and returns the grant revision.</summary>
        internal Task<long> GrantReadAsync(
            CancellationToken cancellationToken
        ) => GrantAsync(ScimDeviceDelegatedOperations.Read, cancellationToken);

        /// <summary>Lets the creator delegate the given rights to the peer and returns the grant revision.</summary>
        internal Task<long> GrantAsync(
            ScimDeviceDelegatedOperations rights,
            CancellationToken cancellationToken
        ) => Grants.ChangeAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Owner,
            Type,
            Id,
            ScimDeviceGrantsValues.DelegatedDevice.Peer.ActorId,
            rights,
            false,
            0,
            "ticket-123",
            "v1",
            cancellationToken);

        /// <summary>Lets the creator withdraw every right of the peer after the given grant revision.</summary>
        internal Task<long> RevokeAsync(
            long first,
            CancellationToken cancellationToken
        ) => Grants.ChangeAsync(
            ScimDeviceGrantsValues.DelegatedDevice.Owner,
            Type,
            Id,
            ScimDeviceGrantsValues.DelegatedDevice.Peer.ActorId,
            ScimDeviceDelegatedOperations.None,
            false,
            first,
            "withdrawn",
            "v1",
            cancellationToken);
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    private sealed class CreatorAuthority : IScimDeviceGrantAuthority
    {
        public bool CanManage(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            string targetActor,
            bool actingAsCreator,
            ScimDeviceDelegatedOperations newRights,
            string reason,
            string policyGeneration
        ) => actingAsCreator;
    }
}
