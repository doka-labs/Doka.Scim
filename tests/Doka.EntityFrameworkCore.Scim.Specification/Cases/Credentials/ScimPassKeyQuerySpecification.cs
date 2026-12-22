using Doka.AspNetCore.Scim.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimPassKeyQuerySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Ble = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";
    private const string Pairing = ScimSchemaUris.PairingPassKey;

    protected ScimPassKeyQuerySpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SealedKeyPresenceFilter_CountsEveryPairedDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var devices = await PairedDevices.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var first = await devices.Search.SearchAsync(devices.Request, TestCancellationToken);

        // Assert
        Assert.Equal(3, first.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NextPageOfSealedKeyPresence_ReturnsAnotherDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var devices = await PairedDevices.StartAsync(Server, databaseLevel, efLevel);
        var first = await devices.Search.SearchAsync(devices.Request, TestCancellationToken);

        // Act
        var second = await devices.Search.SearchAsync(
            devices.Request with { After = first.Next },
            TestCancellationToken);

        // Assert
        Assert.NotEqual(
            Assert.Single(first.Resources)
                .Id,
            Assert.Single(second.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SealedKeyPresencePage_NamesThePairingMethodWithoutTheSealedKey(
        int databaseLevel,
        int efLevel,
        bool secondPage
    )
    {
        // Arrange
        await using var devices = await PairedDevices.StartAsync(Server, databaseLevel, efLevel);
        var request = secondPage
            ? devices.Request with
            {
                After = (await devices.Search.SearchAsync(devices.Request, TestCancellationToken)).Next,
            }
            : devices.Request;

        // Act
        var page = await devices.Search.SearchAsync(request, TestCancellationToken);

        // Assert
        Assert.NotNull(page.Snapshots);
        var bluetooth = Assert
            .Single(page.Snapshots)
            .Resource
            .GetProperty(Ble);

        Assert.Equal(
            Pairing,
            Assert
                .Single(
                    bluetooth
                        .GetProperty("pairingMethods")
                        .EnumerateArray())
                .GetString());

        Assert.False(bluetooth.TryGetProperty(Pairing, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_CountOnlySortedBySealedKey_CountsWithoutResourcesOrNextPage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var devices = await PairedDevices.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var counted = await devices.Search.SearchAsync(devices.CountOnly, TestCancellationToken);

        // Assert
        Assert.Equal(3, counted.TotalResults);
        Assert.Empty(counted.Resources);
        Assert.Null(counted.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SealedKeyValueFilter_Throws400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var devices = await PairedDevices.StartAsync(Server, databaseLevel, efLevel);
        var valueFilter = PairedDevices.Filter(Pairing + ":key eq 2");

        // Act
        var error = await Record.ExceptionAsync(() => devices.Search.SearchAsync(
            devices.CountOnly with { Filter = valueFilter },
            TestCancellationToken));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortBySealedKeyWithoutReadableExtension_Throws403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var devices = await PairedDevices.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => devices.Search.SearchAsync(
            devices.CountOnly with
            {
                Filter = null,
                CanReadSchema = schema => schema != Ble,
            },
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortBySealedKeyWithoutCredentialDisclosure_Throws403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var devices = await PairedDevices.StartAsync(Server, databaseLevel, efLevel);
        var withoutCredentialGrant = new EfScimIdentitySearch<DbContext>(devices.Db, new ScimUserNamePreparation());

        // Act
        var error = await Record.ExceptionAsync(() => withoutCredentialGrant.SearchAsync(
            devices.CountOnly with { Filter = null },
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    /// <summary>
    /// Three Bluetooth devices whose pass keys are sealed, and a search whose credential disclosure may query the
    /// presence of a key but read none.
    /// </summary>
    private sealed class PairedDevices : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;

        private PairedDevices(
            ScimTestDatabase database
        )
        {
            _database = database;
            Db = new DbContext(
                database
                    .UseHost(new DbContextOptionsBuilder())
                    .UseScimStore()
                    .Options);

            Search = new EfScimIdentitySearch<DbContext>(
                Db,
                new ScimUserNamePreparation(),
                new ScimDeviceCredentialStore(disclosure: new PresenceReader()));

            Request = new ScimIdentitySearchRequest(
                ScimPassKeyQueryValues.PairedDevices.Scope,
                ScimDeviceResourceTypes.Device,
                Filter(Pairing + ":key pr"),
                null,
                false,
                1,
                1,
                true,
                null,
                (_, _) => true,
                null,
                CanReadSchema: _ => true);

            CountOnly = Request with
            {
                Count = 0,
                SortBy = Pairing + ":key",
            };
        }

        internal DbContext Db { get; }

        internal EfScimIdentitySearch<DbContext> Search { get; }

        /// <summary>Gets the first page of one device that has a pass key.</summary>
        internal ScimIdentitySearchRequest Request { get; }

        /// <summary>Gets the count of devices with a pass key, sorted by the sealed key.</summary>
        internal ScimIdentitySearchRequest CountOnly { get; }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<PairedDevices> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var devices = new PairedDevices(await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));
            await devices.Db.Database.EnsureCreatedAsync(TestCancellationToken);
            await devices.CreateDevicesAsync(TestCancellationToken);

            return devices;
        }

        internal static ScimFilter Filter(
            string expression
        ) => ScimFilterParser.TryParse(expression, out var filter, out _)
            ? filter
            : throw new InvalidOperationException("The filter does not parse.");

        private async Task CreateDevicesAsync(
            CancellationToken cancellationToken
        )
        {
            var type = ScimDeviceResourceTypes.Device;
            var writer = new EfScimStore<DbContext>(
                Db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                devices: new ScimDeviceCredentialStore(
                    new ScimDeviceCredentialProtection(new EphemeralDataProtectionProvider())),
                dataProtection: new EphemeralDataProtectionProvider());

            foreach (var key in new[] { 0, 2, 10 })
            {
                var body = new Dictionary<string, object>
                {
                    ["schemas"] = new[] { type.BaseSchema.Id, Ble },
                    ["active"] = true,
                    [Ble] = new Dictionary<string, object>
                    {
                        ["deviceMacAddress"] = "02:00:00:00:00:" + key.ToString("X2", CultureInfo.InvariantCulture),
                        ["pairingMethods"] = new[] { Pairing },
                        ["versionSupport"] = new[] { "5.2" },
                        [Pairing] = new { key },
                    },
                };

                await writer.CreateAsync(
                    ScimPassKeyQueryValues.PairedDevices.Scope,
                    type,
                    ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type),
                    cancellationToken);
            }
        }
    }

    private sealed class PresenceReader : IScimDeviceCredentialDisclosure
    {
        public string GetRevision(
            ScimProvisioningScope scope
        ) => "fixture-policy-v1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => false;

        public bool CanQuery(
            ScimProvisioningScope scope,
            string schemaId,
            string attribute,
            IReadOnlyCollection<string>? allowedIds
        ) => scope.SourceId == "network" && schemaId == ScimSchemaUris.PairingPassKey && attribute == "key";
    }
}
