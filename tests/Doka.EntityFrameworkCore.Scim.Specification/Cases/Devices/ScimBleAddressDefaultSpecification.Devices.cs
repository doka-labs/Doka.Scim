using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBleAddressDefaultSpecification<TServer>
{
    /// <summary>
    /// A device store on one open connection; once seeded it holds a device that relies on the BLE address default
    /// and has lost its stored default row, a random device, a device without the BLE extension and a device of
    /// another tenant.
    /// </summary>
    private sealed class BleDevices : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
        private readonly AsyncServiceScope _lifetime;
        private readonly ServiceProvider _provider;

        private BleDevices(
            DbConnection connection,
            ServiceProvider provider
        )
        {
            _connection = connection;
            _provider = provider;
            _lifetime = provider.CreateAsyncScope();
            Db = _lifetime.ServiceProvider.GetRequiredService<Host>();
            Writer = _lifetime.ServiceProvider.GetRequiredService<IScimResourceService>();
            Search = _lifetime.ServiceProvider.GetRequiredService<IScimIdentitySearch>();
        }

        private Host Db { get; }
        internal IScimResourceService Writer { get; }
        private IScimIdentitySearch Search { get; }
        internal ScimProvisioningScope Scope { get; } = new("tenant", "network", "creator");
        internal ScimProvisioningScope Restricted => Scope.WithWritePolicy((_, path) => path != "isRandom");

        public async ValueTask DisposeAsync()
        {
            await _lifetime.DisposeAsync();
            await _provider.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<BleDevices> StartAsync(
            ScimTestDatabase database
        )
        {
            var cancellationToken = TestContext.Current.CancellationToken;

            // WHY: The options callback below is kept by the service registration; it binds the method of the
            // database instead of capturing the variable that the case disposes.
            Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(cancellationToken);
            var provider = new ServiceCollection()
                .AddDbContext<Host>(o => useHost(o, connection))
                .AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing())
                .AddScimResourceStore<Host>()
                .BuildServiceProvider();

            var devices = new BleDevices(connection, provider);
            await devices.Db.Database.EnsureCreatedAsync(cancellationToken);

            return devices;
        }

        internal static async Task<BleDevices> SeedAsync(
            ScimTestDatabase database
        )
        {
            var devices = await StartAsync(database);
            await devices.CreateAsync(Local, devices.Restricted, Device("first", null));
            await devices.CreateAsync(Random, devices.Scope, Device("random", true));
            await devices.CreateAsync(Other, devices.Scope, Device("other", null, false));
            await devices.Writer.CreateAsync(
                new ScimProvisioningScope("elsewhere", "network", "creator"),
                ScimDeviceResourceTypes.Device,
                Device("outside", null),
                TestContext.Current.CancellationToken);

            return devices;
        }

        internal string Id(
            string device
        ) => _ids[device];

        internal Task<ScimIdentityPage> QueryAsync(
            string? filter = null,
            string? sort = null,
            bool read = true,
            int count = 10,
            ScimSearchPosition? after = null
        )
        {
            ScimFilter? parsed = null;
            if (filter is not null
                && !ScimFilterParser.TryParse(AddressKind + " " + filter, out parsed, out _))
            {
                throw new InvalidOperationException("The filter of the case does not parse.");
            }

            return Search.SearchAsync(
                new ScimIdentitySearchRequest(
                    Scope,
                    ScimDeviceResourceTypes.Device,
                    parsed,
                    sort,
                    false,
                    1,
                    count,
                    true,
                    after,
                    (_, field) => read || field != "isRandom",
                    null,
                    CanReadSchema: _ => true),
                TestContext.Current.CancellationToken);
        }

        internal Task<ScimResourceSnapshot> ReplaceRandomAsync(
            bool? random
        ) => Writer.ReplaceAsync(
            Scope,
            ScimDeviceResourceTypes.Device,
            Id(Random),
            Device("random", random),
            null,
            TestContext.Current.CancellationToken);

        internal Task<ScimResourceSnapshot> RemoveIsRandomAsync()
        {
            var remove = ScimPatchParser.Parse(
                Encoding.UTF8.GetBytes(
                    """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                    + """{"op":"remove","path":"PATH"}]}""".Replace("PATH", AddressKind, StringComparison.Ordinal)),
                ScimDeviceResourceTypes.Device);

            return Writer.PatchAsync(
                Scope,
                ScimDeviceResourceTypes.Device,
                Id(Random),
                remove,
                null,
                TestContext.Current.CancellationToken);
        }

        private async Task CreateAsync(
            string device,
            ScimProvisioningScope scope,
            ScimResourceInput input
        )
        {
            var created = await Writer.CreateAsync(
                scope,
                ScimDeviceResourceTypes.Device,
                input,
                TestContext.Current.CancellationToken);

            _ids[device] = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created device has no id.");
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
