using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed class ScimDeviceJournalProtectionTests
{
    private const string Name = "Lamp-7F3A";
    private static readonly ScimProvisioningScope s_scope = new("tenant", "network", "operator");

    [Fact]
    public async Task CreateAsync_DeviceWithRetainedJournalValues_StoresThemEncrypted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(new ScimReplaceableKeyRing(), cancellationToken);

        // Act
        await journey.CreateDeviceAsync(cancellationToken);
        var stored = await journey.StoredValuesAsync(cancellationToken);

        // Assert
        var sealedValues = Assert.Single(stored);
        Assert.NotNull(sealedValues);
        Assert.DoesNotContain(Name, sealedValues, StringComparison.Ordinal);
        Assert.DoesNotContain("displayName", sealedValues, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAsync_Device_StoresItsChangedPathsEncrypted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(new ScimReplaceableKeyRing(), cancellationToken);

        // Act
        await journey.CreateDeviceAsync(cancellationToken);
        var stored = await journey.StoredPathsAsync(cancellationToken);

        // Assert
        Assert.DoesNotContain("displayName", Assert.Single(stored), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAsync_Device_KeepsTheJournalMetadataReadable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(new ScimReplaceableKeyRing(), cancellationToken);

        // Act
        var id = await journey.CreateDeviceAsync(cancellationToken);
        var stored = await journey.StoredMetadataAsync(cancellationToken);

        // Assert
        Assert.Equal(["tenant", "network", id, "Device", "operator", "create"], stored);
    }

    [Fact]
    public async Task CreateAsync_EndpointApp_StoresItsJournalEncrypted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(new ScimReplaceableKeyRing(), cancellationToken);

        // Act
        await journey.CreateEndpointAppAsync(cancellationToken);
        var values = await journey.StoredValuesAsync(cancellationToken);
        var paths = await journey.StoredPathsAsync(cancellationToken);

        // Assert
        var sealedValues = Assert.Single(values);
        Assert.NotNull(sealedValues);
        Assert.DoesNotContain(Name, sealedValues, StringComparison.Ordinal);
        Assert.DoesNotContain("applicationName", sealedValues, StringComparison.Ordinal);
        Assert.DoesNotContain("applicationName", Assert.Single(paths), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_AuthorizedJournalReadOfADevice_ReturnsTheDecryptedPaths()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(new ScimReplaceableKeyRing(), cancellationToken);

        var id = await journey.CreateDeviceAsync(cancellationToken);

        // Act
        var page = await journey.ReadJournalAsync(id, cancellationToken);

        // Assert
        Assert.Contains(
            "displayName",
            Assert.Single(page.Entries)
                .ChangedPaths);
    }

    [Fact]
    public async Task CreateAsync_UserWithRetainedJournalValues_StoresThemReadable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(new ScimReplaceableKeyRing(), cancellationToken);

        // Act
        await journey.CreateUserAsync(cancellationToken);
        var stored = await journey.StoredValuesAsync(cancellationToken);

        // Assert
        Assert.Contains(Name, Assert.Single(stored), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_AuthorizedJournalReadOfADevice_ReturnsTheDecryptedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(new ScimReplaceableKeyRing(), cancellationToken);

        var id = await journey.CreateDeviceAsync(cancellationToken);

        // Act
        var page = await journey.ReadJournalAsync(id, cancellationToken);

        // Assert
        var revision = Assert.Single(page.Entries);
        Assert.Equal(
            Name,
            revision
                .Values["displayName"]
                .After
                ?.GetString());
    }

    [Fact]
    public async Task CreateAsync_DeviceWithRetainedJournalValuesWithoutDataProtection_Returns503AndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeviceJourney.StartAsync(null, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.CreateDeviceAsync(cancellationToken));
        var stored = await journey.StoredValuesAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, failure.Status);
        Assert.Empty(stored);
    }

    private sealed class DeviceJourney : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly AsyncServiceScope _scope;
        private readonly ServiceProvider _services;

        private DeviceJourney(
            SqliteConnection connection,
            ServiceProvider services
        )
        {
            _connection = connection;
            _services = services;
            _scope = services.CreateAsyncScope();
        }

        private Host Db => _scope.ServiceProvider.GetRequiredService<Host>();

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _services.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<DeviceJourney> StartAsync(
            IDataProtectionProvider? keys,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(cancellationToken);
            var services = new ServiceCollection();
            services.AddLogging();
            if (keys is not null)
            {
                services.AddSingleton(keys);
                services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
            }

            services.AddSingleton<ScimJournalPolicy, ReleaseEverything>();
            services.AddDbContext<Host>(options => options.UseSqlite(connection, provider => provider.UseScim()));
            services.AddScimResourceStore<Host>();
            var journey = new DeviceJourney(connection, services.BuildServiceProvider());
            await journey.Db.Database.EnsureCreatedAsync(cancellationToken);

            return journey;
        }

        internal async Task<string> CreateDeviceAsync(
            CancellationToken cancellationToken
        )
        {
            var type = ScimDeviceResourceTypes.Device;
            var created = await Store()
                .CreateAsync(
                    s_scope,
                    type,
                    ScimResourceInputValidator.Parse(
                        JsonSerializer.SerializeToUtf8Bytes(
                            new
                            {
                                schemas = new[] { type.BaseSchema.Id },
                                displayName = Name,
                                active = true,
                            }),
                        type),
                    cancellationToken);

            return ScimSqliteInventory.IdOf(created);
        }

        internal Task<ScimResourceSnapshot> CreateEndpointAppAsync(
            CancellationToken cancellationToken
        )
        {
            var type = ScimDeviceResourceTypes.EndpointApp;

            return Store()
                .CreateAsync(
                    s_scope,
                    type,
                    ScimResourceInputValidator.Parse(
                        JsonSerializer.SerializeToUtf8Bytes(
                            new
                            {
                                schemas = new[] { type.BaseSchema.Id },
                                applicationType = "deviceControl",
                                applicationName = Name,
                            }),
                        type),
                    cancellationToken);
        }

        internal Task<ScimResourceSnapshot> CreateUserAsync(
            CancellationToken cancellationToken
        )
        {
            var type = ScimIdentityResourceTypes.User;

            return Store()
                .CreateAsync(
                    s_scope,
                    type,
                    ScimResourceInputValidator.Parse(
                        JsonSerializer.SerializeToUtf8Bytes(
                            new
                            {
                                schemas = new[] { type.BaseSchema.Id },
                                userName = "ada",
                                displayName = Name,
                            }),
                        type),
                    cancellationToken);
        }

        internal Task<List<string?>> StoredValuesAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Select(row => EF.Property<string?>(row, "ReleasedValues"))
            .ToListAsync(cancellationToken);

        internal Task<List<string>> StoredPathsAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Select(row => row.ChangedAttributes)
            .ToListAsync(cancellationToken);

        internal Task<string[]> StoredMetadataAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Select(row => new[]
            {
                row.TenantId,
                row.SourceId,
                row.ResourceId,
                row.ResourceType,
                row.ActorId,
                row.Operation,
            })
            .SingleAsync(cancellationToken);

        internal Task<ScimJournalPage> ReadJournalAsync(
            string id,
            CancellationToken cancellationToken
        ) => _scope
            .ServiceProvider
            .GetRequiredService<IScimJournal>()
            .ReadAsync(
                s_scope,
                ScimDeviceResourceTypes.Device.Name,
                id,
                0,
                10,
                null,
                null,
                cancellationToken);

        private EfScimStore<Host> Store() => _scope.ServiceProvider.GetRequiredService<EfScimStore<Host>>();
    }

    private sealed class ReleaseEverything : ScimJournalPolicy
    {
        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => true;

        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => path is "displayName" or "applicationName";

        public override bool ReadPath(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => true;

        public override bool ReadValue(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => true;
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
