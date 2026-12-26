using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceCreatorSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimDeviceCreatorSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimResourceTypeDefinition DeviceType(
        bool endpoint
    ) => endpoint
        ? ScimDeviceResourceTypes.EndpointApp
        : ScimDeviceResourceTypes.Device;

    /// <summary>Builds a minimal device, or an endpoint application with the given name.</summary>
    private static ScimResourceInput DeviceInput(
        ScimResourceTypeDefinition type,
        bool endpoint,
        string applicationName
    ) => ScimResourceInputValidator.Parse(
        endpoint
            ? JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    applicationName,
                    applicationType = "deviceControl",
                })
            : JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    active = true,
                }),
        type);

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The device has no id.");

    private static string Text(
        long revision
    ) => revision.ToString(CultureInfo.InvariantCulture);

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>
    /// A host whose device administration asks the test authority, on its own connection and with its own store
    /// prefix and tracking behavior.
    /// </summary>
    private sealed class DeviceRig : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;

        private DeviceRig(
            ScimTestDatabase database,
            DbConnection connection,
            string prefix,
            QueryTrackingBehavior tracking,
            bool withLifecycle
        )
        {
            _database = database;
            _connection = connection;
            var services = new ServiceCollection()
                .AddDbContext<Host>(options => database
                    .UseHost(options, connection)
                    .UseQueryTrackingBehavior(tracking))
                .AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing())
                .AddScimResourceStore<Host>(prefix);

            services.AddSingleton<IScimDeviceGrantAuthority>(Authority);
            if (withLifecycle)
            {
                services.AddSingleton<IScimDeviceCreatorLifecycleAuthority>(Authority);
            }

            services.AddSingleton<IScimEndpointAuthenticationPolicy>(Authority);
            Provider = services.BuildServiceProvider();
        }

        internal Authority Authority { get; } = new();

        internal ServiceProvider Provider { get; }

        public async ValueTask DisposeAsync()
        {
            await Provider.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<DeviceRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            string prefix,
            QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll,
            bool withLifecycle = true
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var rig = new DeviceRig(database, connection, prefix, tracking, withLifecycle);
            await using var setup = rig.Provider.CreateAsyncScope();
            await setup
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(TestCancellationToken);

            return rig;
        }
    }

    private sealed class Authority : IScimDeviceCreatorLifecycleAuthority, IScimDeviceGrantAuthority,
        IScimEndpointAuthenticationPolicy
    {
        internal ScimDeviceCreatorDecision? Verified { get; set; }
        internal int BasisChecksRemaining { get; set; } = int.MaxValue;
        internal int GrantChecksRemaining { get; set; } = int.MaxValue;
        internal int RechecksRemaining { get; set; } = int.MaxValue;

        public Task<bool> AuthorizeAsync(
            ScimProvisioningScope scope,
            ScimDeviceCreatorDecision decision,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            RechecksRemaining-- > 0
            && decision == Verified
            && scope is { ActorId: "admin", TenantId: "tenant", SourceId: "idp" });

        public bool CanManage(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            string targetActor,
            bool actingAsCreator,
            ScimDeviceDelegatedOperations newRights,
            string reason,
            string policyGeneration
        ) => GrantChecksRemaining-- > 0 && (actingAsCreator || scope.ActorId == "admin");

        public bool CanManageAdministrativeBasis(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            string targetActor,
            string basisId,
            ScimDeviceDelegatedOperations newRights,
            bool paused,
            string reason,
            string policyGeneration
        ) => BasisChecksRemaining-- > 0 && scope.ActorId == "admin" && basisId is "service-desk" or "maintenance";

        public ScimEndpointAuthentication ChooseAuthentication(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            JsonElement certificateInfo
        ) => ScimEndpointAuthentication.Prearranged;
    }
}
