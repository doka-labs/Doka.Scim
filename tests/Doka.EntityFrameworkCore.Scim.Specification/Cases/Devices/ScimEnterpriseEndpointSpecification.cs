using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;
using static Doka.EntityFrameworkCore.Scim.Specification.ScimEnterpriseRouting;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEnterpriseEndpointSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimEnterpriseEndpointSpecification(
        TServer server
    ) : base(server) { }

    private static string Extension => ScimDeviceSchemas.DeviceExtensions
        .Single(schema => schema.TryGetAttribute("applications", out _))
        .Id;

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task GetAsync_DeviceWithClientEndpoints_ReturnsOnlyTheAssignedControlEndpoint(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);

        // Act
        var persisted = await store.Read.GetAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            cancellationToken);

        // Assert
        Assert.NotNull(persisted);
        var fields = persisted.Resource.GetProperty(Extension);
        Assert.Equal(
            "https://services.example/control/" + device.DeviceId,
            fields
                .GetProperty("deviceControlEnterpriseEndpoint")
                .GetString());

        Assert.False(fields.TryGetProperty("telemetryEnterpriseEndpoint", out _));
    }

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task GetAsync_DeviceReferencingAnApp_ReturnsTheCanonicalAppReference(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);

        // Act
        var persisted = await store.Read.GetAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            cancellationToken);

        // Assert
        Assert.NotNull(persisted);
        var application = persisted
            .Resource
            .GetProperty(Extension)
            .GetProperty("applications")[0];

        Assert.Equal(
            "https://example.org/scim/v2" + collection + "/" + device.AppId,
            application
                .GetProperty("$ref")
                .GetString());

        Assert.Equal(
            device.AppId,
            application
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines("/EndpointApps", "/scim/v9", 1)]
    [DatabaseLines("/EndpointApps", "/other/v9", 0)]
    [DatabaseLines("/Control:Apps", "/scim/v9", 1)]
    [DatabaseLines("/Control:Apps", "/other/v9", 0)]
    [DatabaseLines("/Control%3AApps", "/scim/v9", 1)]
    [DatabaseLines("/Control%3AApps", "/other/v9", 0)]
    public async Task SearchAsync_ByApplicationReference_MatchesTheReferenceUnderAnyScimMountOnly(
        int databaseLevel,
        int efLevel,
        string collection,
        string mount,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);
        var reference = "https://example.org" + mount + collection + "/" + device.AppId;
        var expression = Extension + ":applications[$ref eq " + JsonSerializer.Serialize(reference) + "]";
        if (!ScimFilterParser.TryParse(expression, out var filter, out _))
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        var request = new ScimIdentitySearchRequest(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            filter,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true);

        // Act
        var result = await store.Search.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Equal(expected, result.TotalResults);
        Assert.Equal(
            Enumerable
                .Repeat(device.DeviceId, expected)
                .ToArray(),
            result
                .Resources
                .Select(resource => resource.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task ReplaceAsync_SameDeviceInput_KeepsTheRevision(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);
        var persisted = await store.Read.GetAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            cancellationToken);

        if (persisted is null)
        {
            throw new InvalidOperationException("The arranged value persisted is missing.");
        }

        // Act
        var replaced = await store.Read.ReplaceAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            device.Input,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(persisted.Revision, replaced.Revision);
    }

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task CreateAsync_DeviceReferencingAnAppOfAnotherSource_Throws(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);
        using var separate = store.Provider.CreateScope();
        var foreign = new ScimProvisioningScope("tenant", "other", "owner", serviceBase: device.Scope.ServiceBase);

        // Act
        var failure = await Record.ExceptionAsync(() => separate
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(foreign, ScimDeviceResourceTypes.Device, device.Input, cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
    }

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task ReplaceAsync_ChangedDeviceAfterItsAppWasDeleted_KeepsTheStoredReferenceUnderTheNextRevision(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);
        var persisted = await store.Read.GetAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            cancellationToken);

        if (persisted is null)
        {
            throw new InvalidOperationException("The arranged value persisted is missing.");
        }

        await store.Read.DeleteAsync(device.Scope, device.AppType, device.AppId, null, cancellationToken);

        // Act
        var revised = await store.Read.ReplaceAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            ChangedDevice(device),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(persisted.Revision + 1, revised.Revision);
        Assert.Equal(
            persisted
                .Resource
                .GetProperty(Extension)
                .GetProperty("applications")
                .GetRawText(),
            revised
                .Resource
                .GetProperty(Extension)
                .GetProperty("applications")
                .GetRawText());

        Assert.Empty(store.Routing.LastLiveApps);
        Assert.Null(await store.Read.GetAsync(device.Scope, device.AppType, device.AppId, cancellationToken));
    }

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task PatchAsync_UnrelatedFieldAfterTheAppWasDeleted_AdvancesTheRevision(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);
        var revised = await DeleteAppAndReviseDeviceAsync(store, device, cancellationToken);

        // Act
        var patched = await store.Read.PatchAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            DisplayNameEdit(),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(revised.Revision + 1, patched.Revision);
    }

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task PatchAsync_RebindingTheDeletedApp_ThrowsAndKeepsTheRevision(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);
        await DeleteAppAndReviseDeviceAsync(store, device, cancellationToken);
        var patched = await store.Read.PatchAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            DisplayNameEdit(),
            null,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => store.Read.PatchAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            RebindEdit(device),
            null,
            cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
        var stored = await store.Read.GetAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            cancellationToken);

        Assert.Equal(patched.Revision, stored?.Revision);
    }

    [Theory]
    [DatabaseLines("/EndpointApps")]
    [DatabaseLines("/Control:Apps")]
    [DatabaseLines("/Control%3AApps")]
    public async Task CreateAsync_DeviceReferencingADeletedApp_ThrowsAndKeepsOnlyTheExistingDevice(
        int databaseLevel,
        int efLevel,
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateEndpointStoreAsync(databaseLevel, efLevel, cancellationToken);
        var device = await CreateDeviceWithAppAsync(store, collection, cancellationToken);
        await DeleteAppAndReviseDeviceAsync(store, device, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => store.Read.CreateAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            ChangedDevice(device),
            cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(
            1,
            await store
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));
    }

    private static ImmutableArray<ScimPatchOperation> DisplayNameEdit() => ScimPatchParser.ParseElement(
        JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "displayName",
                        value = "next",
                    },
                },
            }),
        ScimDeviceResourceTypes.Device);

    private static ImmutableArray<ScimPatchOperation> RebindEdit(
        DeviceWithApp device
    ) => ScimPatchParser.ParseElement(
        JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = Extension + ":applications",
                        value = new[] { new { value = device.AppId } },
                    },
                },
            }),
        ScimDeviceResourceTypes.Device);

    private static ScimResourceInput ChangedDevice(
        DeviceWithApp device
    )
    {
        var client = device
            .Client
            .DeepClone()
            .AsObject();

        client["displayName"] = "changed";

        return ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(client),
            ScimDeviceResourceTypes.Device);
    }

    private static async Task<ScimResourceSnapshot> DeleteAppAndReviseDeviceAsync(
        EndpointStore store,
        DeviceWithApp device,
        CancellationToken cancellationToken
    )
    {
        await store.Read.DeleteAsync(device.Scope, device.AppType, device.AppId, null, cancellationToken);

        return await store.Read.ReplaceAsync(
            device.Scope,
            ScimDeviceResourceTypes.Device,
            device.DeviceId,
            ChangedDevice(device),
            null,
            cancellationToken);
    }

    /// <summary>
    /// Creates an endpoint app under the given collection and a device that names client endpoints, the app id in
    /// upper case and an untrusted reference.
    /// </summary>
    private static async Task<DeviceWithApp> CreateDeviceWithAppAsync(
        EndpointStore store,
        string collection,
        CancellationToken cancellationToken
    )
    {
        var standard = ScimDeviceResourceTypes.EndpointApp;
        var appType = new ScimResourceTypeDefinition(
            standard.Name,
            collection,
            standard.BaseSchema,
            standard.Extensions);

        var scope = new ScimProvisioningScope(
            "tenant",
            "idp",
            "owner",
            serviceBase: new Uri("https://example.org/scim/v2/"),
            referenceTypes: [appType, ScimDeviceResourceTypes.Device]);

        var app = await store.Writer.CreateAsync(
            scope,
            appType,
            ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { appType.BaseSchema.Id },
                        applicationName = "owner",
                        applicationType = "deviceControl",
                    }),
                appType),
            cancellationToken);

        var appId = app
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The app has no id.");

        var type = ScimDeviceResourceTypes.Device;
        var client = new JsonObject
        {
            ["schemas"] = new JsonArray(type.BaseSchema.Id, Extension),
            ["active"] = true,
            [Extension] = new JsonObject
            {
                ["deviceControlEnterpriseEndpoint"] = "https://ignored.invalid",
                ["telemetryEnterpriseEndpoint"] = "https://ignored.invalid",
                ["applications"] = new JsonArray(
                    new JsonObject
                    {
                        ["value"] = appId.ToUpperInvariant(),
                        ["$ref"] = "https://untrusted.invalid",
                    }),
            },
        };

        var input = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(client), type);
        var device = await store.Writer.CreateAsync(scope, type, input, cancellationToken);

        return new DeviceWithApp(
            appType,
            scope,
            appId,
            Assert.IsType<string>(
                device
                    .Resource
                    .GetProperty("id")
                    .GetString()),
            client,
            input);
    }

    /// <summary>
    /// Creates the database and a store with the routing double, writing through one scope and reading through another.
    /// </summary>
    private async Task<EndpointStore> CreateEndpointStoreAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: The options callback below is kept by the service registration; it binds the method of the database
        // instead of capturing the variable that the store disposes.
        Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
        var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        Assert
            .IsType<ITestOutputHelper>(TestContext.Current.TestOutputHelper, exactMatch: false)
            .WriteLine("Database runtime: " + connection.ServerVersion);

        var routing = new Routing();
        var provider = new ServiceCollection()
            .AddDbContext<Host>(options => useHost(options, connection))
            .AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing())
            .AddScimResourceStore<Host>()
            .AddSingleton<IScimEnterpriseEndpointResolver>(routing)
            .AddSingleton<IScimEndpointAuthenticationPolicy>(routing)
            .BuildServiceProvider();

        var store = new EndpointStore(database, connection, provider, routing);
        await store
            .Write
            .ServiceProvider
            .GetRequiredService<Host>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        return store;
    }

    private sealed record DeviceWithApp(
        ScimResourceTypeDefinition AppType,
        ScimProvisioningScope Scope,
        string AppId,
        string DeviceId,
        JsonObject Client,
        ScimResourceInput Input
    );

    /// <summary>
    /// Database, connection and provider with a write scope and a separate read scope, disposed in reverse order.
    /// </summary>
    private sealed class EndpointStore : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly IServiceScope _readScope;

        internal EndpointStore(
            ScimTestDatabase database,
            DbConnection connection,
            ServiceProvider provider,
            Routing routing
        )
        {
            _database = database;
            _connection = connection;
            Provider = provider;
            Routing = routing;
            Write = provider.CreateScope();
            _readScope = provider.CreateScope();
        }

        internal ServiceProvider Provider { get; }

        internal Routing Routing { get; }

        internal IServiceScope Write { get; }

        internal IScimResourceService Writer => Write.ServiceProvider.GetRequiredService<IScimResourceService>();

        internal IScimResourceService Read => _readScope.ServiceProvider.GetRequiredService<IScimResourceService>();

        internal IScimIdentitySearch Search => _readScope.ServiceProvider.GetRequiredService<IScimIdentitySearch>();

        internal Host Db => _readScope.ServiceProvider.GetRequiredService<Host>();

        public async ValueTask DisposeAsync()
        {
            _readScope.Dispose();
            Write.Dispose();
            await Provider.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }
    }
}
