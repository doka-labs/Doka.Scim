using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A store for devices and endpoint apps with the shipped enrollment policy. Every call runs in its own scope, so a
///     read returns what the database stored.
/// </summary>
internal sealed class ScimDeviceStorageLab : IAsyncDisposable
{
    internal const string ServiceBase = "https://example.org/scim/v2/";

    private readonly CancellationToken _cancellationToken;
    private readonly ScimTestDatabase _database;
    private readonly ServiceProvider _provider;

    private ScimDeviceStorageLab(
        ScimTestDatabase database,
        ServiceProvider provider,
        Enrollment enrollment,
        Resolver? resolver,
        CancellationToken cancellationToken
    )
    {
        _database = database;
        _provider = provider;
        Trust = enrollment;
        Routes = resolver;
        _cancellationToken = cancellationToken;
    }

    internal static ScimProvisioningScope Scope { get; } = new(
        "tenant",
        "network",
        "owner",
        serviceBase: new Uri(ServiceBase),
        referenceTypes: [ScimDeviceResourceTypes.EndpointApp, ScimDeviceResourceTypes.Device]);

    internal static ScimResourceTypeDefinition Device => ScimDeviceResourceTypes.Device;

    internal static ScimResourceTypeDefinition EndpointApp => ScimDeviceResourceTypes.EndpointApp;

    /// <summary>The access that a consuming telemetry service asks for.</summary>
    internal static ScimEndpointAccess Access { get; } = new(Scope.TenantId, "service", "telemetry", "meter-1", "read");

    internal Enrollment Trust { get; }

    /// <summary>The service routing of the host; null when the host registered none.</summary>
    internal Resolver? Routes { get; }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _database.DisposeAsync();
    }

    internal static async Task<ScimDeviceStorageLab> StartAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken,
        bool withRoutes = true
    )
    {
        // WHY: The registration keeps this method, not the variable that the lab disposes.
        Func<DbContextOptionsBuilder, string, DbContextOptionsBuilder> useScim = database.UseScim;
        var enrollment = new Enrollment();
        var resolver = withRoutes
            ? new Resolver()
            : null;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
        services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        services.AddSingleton<IScimDeviceCredentialDisclosure>(enrollment);
        services.AddSingleton<IScimEndpointEnrollmentAuthority>(enrollment);
        services.AddSingleton<IScimEndpointAuthenticationPolicy, ScimEndpointEnrollmentPolicy>();
        if (resolver is not null)
        {
            services.AddSingleton<IScimEnterpriseEndpointResolver>(resolver);
        }

        services.AddSingleton<IScimDeviceGrantAuthority>(enrollment);
        services.AddScoped(_ => enrollment.Ids);
        services.AddDbContext<Host>(builder => useScim(builder, "Storage_"));
        services.AddScimResourceStore<Host>("Storage_");
        var provider = services.BuildServiceProvider();
        await using (var setup = provider.CreateAsyncScope())
        {
            await setup
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        return new ScimDeviceStorageLab(database, provider, enrollment, resolver, cancellationToken);
    }

    internal static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");

    internal Task<ScimResourceSnapshot> CreateAsync(
        ScimResourceTypeDefinition type,
        string json
    ) => RunAsync(store => store.CreateAsync(Scope, type, Parse(type, json), _cancellationToken));

    internal async Task<string> ArrangeAsync(
        ScimResourceTypeDefinition type,
        string json
    ) => IdOf(await CreateAsync(type, json));

    internal Task<ScimResourceSnapshot> ReplaceAsync(
        ScimResourceTypeDefinition type,
        string id,
        string json
    ) => RunAsync(store => store.ReplaceAsync(Scope, type, id, Parse(type, json), null, _cancellationToken));

    /// <summary>Applies the operations, given as the elements of the Operations array.</summary>
    internal Task<ScimResourceSnapshot> PatchAsync(
        ScimResourceTypeDefinition type,
        string id,
        string operations
    ) => RunAsync(store => store.PatchAsync(
        Scope,
        type,
        id,
        ScimPatchParser.ParseElement(
            JsonSerializer.Deserialize<JsonElement>(
                $$"""{"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[{{operations}}]}"""),
            type),
        null,
        _cancellationToken));

    /// <summary>Opens the token check of a consuming service on the store.</summary>
    internal async Task<bool> VerifyTokenAsync(
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer,
        ReadOnlyMemory<byte> token
    )
    {
        await using var scope = _provider.CreateAsyncScope();

        return await CredentialsOf(scope.ServiceProvider)
            .VerifyTokenAsync(binding, peer, token, _cancellationToken);
    }

    /// <summary>Lets a consuming service with the installed permissions decide one access.</summary>
    internal async Task<bool> TryUseAsync(
        ScimInstalledEndpointAccess installed,
        ScimEndpointAccess access,
        ScimEndpointPeer peer,
        ReadOnlyMemory<byte> token
    )
    {
        await using var scope = _provider.CreateAsyncScope();

        return await new ScimEndpointAccessEvaluator(installed, CredentialsOf(scope.ServiceProvider)).TryUseAsync(
            access,
            peer,
            token,
            _cancellationToken);
    }

    /// <summary>Returns the identity of the only credential assignment of an app.</summary>
    internal async Task<string> ReadAssignmentAsync(
        string id
    )
    {
        var storage = ScimIdentityReservation.KeyFor(Scope.TenantId, Scope.SourceId, id);
        await using var scope = _provider.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimDeviceCredentialRecord>()
            .Where(row => row.StorageKey == storage)
            .Select(row => row.AssignmentId)
            .SingleAsync(_cancellationToken);
    }

    private static EfScimEndpointCredentials<Host> CredentialsOf(
        IServiceProvider services
    ) => new(services.GetRequiredService<Host>(), services.GetRequiredService<ScimDeviceCredentialStore>());

    /// <summary>Creates the resource as another actor of the same source.</summary>
    internal Task<ScimResourceSnapshot> CreateAsAsync(
        string actor,
        ScimResourceTypeDefinition type,
        string json
    ) => RunAsync(store => store.CreateAsync(ScopeOf(actor), type, Parse(type, json), _cancellationToken));

    /// <summary>Reads the resource as another actor of the same source; null when the actor may not see it.</summary>
    internal Task<ScimResourceSnapshot?> ReadAsAsync(
        string actor,
        ScimResourceTypeDefinition type,
        string id
    ) => RunAsync(store => store.GetAsync(ScopeOf(actor), type, id, _cancellationToken));

    /// <summary>Lets the owner give another actor read access to one resource.</summary>
    internal async Task GrantReadAsync(
        string actor,
        ScimResourceTypeDefinition type,
        string id
    )
    {
        await using var scope = _provider.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<ScimDeviceAdministration<Host>>()
            .ChangeAsync(
                Scope,
                type,
                id,
                actor,
                ScimDeviceDelegatedOperations.Read,
                false,
                0,
                "ticket",
                "v1",
                _cancellationToken);
    }

    internal async Task DeleteAsync(
        ScimResourceTypeDefinition type,
        string id
    )
    {
        await using var scope = _provider.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .DeleteAsync(Scope, type, id, null, _cancellationToken);
    }

    internal async Task<ScimResourceSnapshot> ReadAsync(
        ScimResourceTypeDefinition type,
        string id
    ) => await RunAsync(store => store.GetAsync(Scope, type, id, _cancellationToken))
        ?? throw new InvalidOperationException("The stored resource is missing.");

    internal async Task<ScimIdentityPage> SearchAsync(
        ScimResourceTypeDefinition type,
        string? filter,
        string? sortBy = null,
        int count = 100,
        ScimSearchPosition? after = null
    )
    {
        ScimFilter? parsed = null;
        if (filter is not null
            && !ScimFilterParser.TryParse(filter, out parsed, out _))
        {
            throw new InvalidOperationException("The filter does not parse.");
        }

        await using var scope = _provider.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<IScimIdentitySearch>()
            .SearchAsync(
                new ScimIdentitySearchRequest(
                    Scope,
                    type,
                    parsed,
                    sortBy,
                    false,
                    1,
                    count,
                    true,
                    after,
                    (_, _) => true,
                    null,
                    CanReadSchema: _ => true),
                _cancellationToken);
    }

    /// <summary>Returns the ids that a filter matches, in ordinal order.</summary>
    internal async Task<string[]> FindAsync(
        ScimResourceTypeDefinition type,
        string filter
    ) => (await SearchAsync(type, filter))
        .Resources
        .Select(row => row.Id)
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>Walks the sorted collection with a cursor and one resource per page.</summary>
    internal async Task<string[]> WalkAsync(
        ScimResourceTypeDefinition type,
        string sortBy
    )
    {
        List<string> ids = [];
        ScimSearchPosition? after = null;
        do
        {
            var page = await SearchAsync(type, null, sortBy, 1, after);
            ids.AddRange(page.Resources.Select(row => row.Id));
            after = page.Next;
        } while (after is not null
            && ids.Count < 10);

        return ids.ToArray();
    }

    internal async Task<int> CountAsync<T>()
        where T : class
    {
        await using var scope = _provider.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<T>()
            .CountAsync(_cancellationToken);
    }

    private static ScimProvisioningScope ScopeOf(
        string actor
    ) => new(
        Scope.TenantId,
        Scope.SourceId,
        actor,
        serviceBase: Scope.ServiceBase,
        referenceTypes: Scope.ReferenceTypes);

    private static ScimResourceInput Parse(
        ScimResourceTypeDefinition type,
        string json
    ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), type);

    private async Task<T> RunAsync<T>(
        Func<IScimResourceService, Task<T>> call
    )
    {
        await using var scope = _provider.CreateAsyncScope();

        return await call(scope.ServiceProvider.GetRequiredService<IScimResourceService>());
    }

    /// <summary>The host agreement of every endpoint app. It also discloses every returnable credential.</summary>
    internal sealed class Enrollment : IScimEndpointEnrollmentAuthority, IScimDeviceCredentialDisclosure,
        IScimDeviceGrantAuthority
    {
        /// <summary>The id policy of the host for new resources.</summary>
        internal ScimResourceIdAllocator Ids { get; set; } = ScimResourceIdAllocator.Default;

        internal List<string> Anchors { get; } = [];

        public string GetRevision(
            ScimProvisioningScope scope
        ) => "1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => true;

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

        public ScimEndpointEnrollment Resolve(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            string? subjectName
        ) => new(
            scope.TenantId,
            scope.SourceId,
            resourceId,
            applicationType,
            "service",
            "1",
            Anchors,
            true);
    }

    /// <summary>The service routing of the host. The default gives each device its own control URL.</summary>
    internal sealed class Resolver : IScimEnterpriseEndpointResolver
    {
        internal Func<string, ScimEnterpriseEndpoints?> Assign { get; set; } = id
            => new ScimEnterpriseEndpoints("https://services.example/control/" + id);

        public Task<ScimEnterpriseEndpoints?> ResolveAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string deviceId,
            IReadOnlyList<string> endpointApplicationIds,
            CancellationToken cancellationToken
        ) => Task.FromResult(Assign(deviceId));
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
