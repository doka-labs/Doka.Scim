using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Importing;
using Microsoft.Extensions.Options;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A host inventory with a main file channel, an extra file channel and the access of their identity, run
///     through the transport-free SCIM operations on one test database.
/// </summary>
internal sealed class ScimFileLab : IAsyncDisposable
{
    internal const string MainChannel = "hr-file";
    internal const string ExtraChannel = "finance-file";
    internal const string BadgeSchema = "urn:example:file:badge";

    /// <summary>A REST channel, which a file run cannot run as.</summary>
    internal const string RestChannel = "hr-rest";

    /// <summary>A file channel that may neither create nor patch.</summary>
    internal const string ReadOnlyChannel = "audit-file";

    /// <summary>
    ///     A main file channel that writes the user fields at a rank below the main channel and reads no externalId.
    /// </summary>
    internal const string BlindChannel = "blind-file";

    private const string Tenant = "tenant";

    private static readonly Uri s_service = new("https://scim.example/scim/v2/");

    // WHY: A host without its own resolver serves the inventory the channel resolution names: the tenant of the
    // channel and the default source.
    private static readonly ScimProvisioningScope s_hostScope = new(Tenant, "inventory", "importer");
    private static readonly ScimProvisioningScope s_channelScope = new(Tenant, "default", "importer");

    private static readonly string[] s_userFields = ["externalId", "userName", "name.givenName", "active"];

    private static readonly string[] s_groupFields = ["externalId", "displayName", "members"];

    private static readonly string[] s_extraFields =
    [
        "locale",
        ScimIdentitySchemas.EnterpriseUser.Id + ":costCenter",
        ScimIdentitySchemas.EnterpriseUser.Id + ":manager",
    ];

    private static readonly ScimChannel[] s_channels =
    [
        new(
            MainChannel,
            ScimChannelKind.File,
            ScimChannelOperations.Read
            | ScimChannelOperations.Create
            | ScimChannelOperations.Replace
            | ScimChannelOperations.Patch
            | ScimChannelOperations.Delete,
            [],
            [
                new ScimChannelResourceGrant("User", s_userFields, s_userFields, Ranks(1)),
                new ScimChannelResourceGrant("Group", s_groupFields, s_groupFields),
            ])
        {
            TenantId = Tenant,
        },
        new(
            ExtraChannel,
            ScimChannelKind.File,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            [],
            [
                // WHY: The channel resolves its keys by externalId without a read grant on it; the key attribute of a
                // file channel is configuration, not data the channel reads.
                new ScimChannelResourceGrant("User", [BadgeSchema + ":badge", .. s_extraFields], s_extraFields),
            ])
        {
            TenantId = Tenant,
        },
        new(
            RestChannel,
            ScimChannelKind.Rest,
            ScimChannelOperations.Read | ScimChannelOperations.Create,
            [],

            // WHY: The file channel and the REST channel of the tenant both write the user fields, which the start
            // allows only with a rank for each writer.
            [new ScimChannelResourceGrant("User", s_userFields, s_userFields, Ranks(0))])
        {
            TenantId = Tenant,
        },
        new(
            BlindChannel,
            ScimChannelKind.File,
            ScimChannelOperations.Read
            | ScimChannelOperations.Create
            | ScimChannelOperations.Replace
            | ScimChannelOperations.Patch,
            [],
            [
                new ScimChannelResourceGrant(
                    "User",
                    s_userFields.Where(field => field != "externalId"),
                    s_userFields,
                    Ranks(0)),
            ])
        {
            TenantId = Tenant,
        },
        new(
            ReadOnlyChannel,
            ScimChannelKind.File,
            ScimChannelOperations.Read,
            [],
            [new ScimChannelResourceGrant("User", s_userFields)])
        {
            TenantId = Tenant,
        },
    ];

    private static readonly Lazy<ServiceProvider> s_channelServices = new(() => new ServiceCollection()
        .AddLogging()
        .AddScimChannels(
            Catalog,
            channels =>
            {
                channels.ServiceBase = s_service;
                foreach (var channel in s_channels)
                {
                    channels.Add(channel);
                }
            })
        .BuildServiceProvider());

    private readonly ScimLocalAdmission _admission = new(new ScimAdmissionOptions(), TimeProvider.System);
    private readonly ScimAdapterHost _host;
    private readonly bool _hostResolver;
    private readonly ScimProvisioningScope _scope;
    private readonly CancellationTokenSource _stop = new();
    private int _creations;

    private ScimFileLab(
        ScimAdapterHost host,
        bool hostResolver
    )
    {
        _host = host;
        _hostResolver = hostResolver;
        _scope = hostResolver
            ? s_hostScope
            : s_channelScope;
    }

    /// <summary>Gets the User type of the inventory, with the enterprise extension and a custom badge schema.</summary>
    internal static ScimResourceTypeDefinition UserType { get; } = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false),
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    BadgeSchema,
                    "Badge",
                    [new ScimAttributeDefinition("badge", ScimAttributeType.Text)]),
                false),
        ]);

    /// <summary>Gets or sets which qualified field paths the identity of the channels may read.</summary>
    internal Func<string, string, bool> CanReadField { get; set; } = (_, _) => true;

    /// <summary>Gets or sets which qualified field paths the identity of the channels may write.</summary>
    internal Func<string, string, bool> CanWriteField { get; set; } = (_, _) => true;

    private static ScimResourceCatalog Catalog => new([UserType, ScimIdentityResourceTypes.Group]);

    /// <summary>Gets the search budget of the channel identity, the default one of an interactive client.</summary>
    internal ScimSearchRateOptions SearchRate { get; } = new();

    /// <summary>
    ///     Gets or sets the step that runs before each authorization of the channel identity, with its operation; it
    ///     may wait or fail.
    /// </summary>
    internal Func<ScimProvisioningOperation, CancellationToken, Task> BeforeAccess { get; set; } =
        (_, _) => Task.CompletedTask;

    /// <summary>Gets or sets the page size of the searches of the channel identity, or null for the default.</summary>
    internal int? SearchPageSize { get; set; }

    /// <summary>Gets or sets whether the host offers the field origins that the store records.</summary>
    internal bool RecordsOrigins { get; set; } = true;

    /// <summary>
    ///     Gets or sets the authorization of a creation, counted from one, at which every run is cancelled.
    /// </summary>
    internal int? StopAtCreation { get; set; }

    public async ValueTask DisposeAsync()
    {
        _stop.Dispose();
        await _host.DisposeAsync();
    }

    /// <summary>
    ///     Starts the lab; without a host resolver the channel resolution alone authorizes the runs, so the host's
    ///     resolver and the channel resolution of a run name different inventories.
    /// </summary>
    internal static async Task<ScimFileLab> StartAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken,
        IInterceptor? interceptor = null,
        bool hostResolver = true
    ) => new(
        await ScimAdapterHost.StartAsync(
            database,
            _ => { },
            builder =>
            {
                if (interceptor is not null)
                {
                    builder.AddInterceptors(interceptor);
                }
            },
            cancellationToken),
        hostResolver);

    private static Dictionary<string, int> Ranks(
        int rank
    ) => s_userFields.ToDictionary(field => field, _ => rank, StringComparer.Ordinal);

    /// <summary>Runs a file through the given channel definition.</summary>
    internal async Task<ScimSourceSyncReport> RunAsync(
        ScimFileChannel channel,
        ScimSourceSnapshot snapshot,
        ScimSourceSyncMode mode,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "importer")], "job"));
        var host = new ScimFileRunHost(caller, new Services(scope.ServiceProvider, this), Catalog, _admission);
        using var run = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);

        return await channel.RunAsync(host, snapshot, mode, run.Token);
    }

    /// <summary>Creates a User through the store, as a SCIM client of the inventory would.</summary>
    internal async Task<string> CreateUserAsync(
        string json,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var created = await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                _scope.WithServiceBase(s_service),
                UserType,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), UserType),
                cancellationToken);

        return created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");
    }

    internal async Task<JsonElement> GetAsync(
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var stored = await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(_scope.WithServiceBase(s_service), type, id, cancellationToken);

        return stored?.Resource ?? throw new InvalidOperationException("The arranged resource is missing.");
    }

    internal async Task<IReadOnlyList<(string ResourceId, string ResourceType, string? ExternalId, long Revision)>>
        ReadAsync(
            ScimResourceTypeDefinition? type,
            CancellationToken cancellationToken
        )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var rows = await scope
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.SourceId == _scope.SourceId && (type == null || row.ResourceType == type.Name))
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.ResourceType,
                row.ExternalId,
                row.Revision,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => (row.Id, row.ResourceType, row.ExternalId, row.Revision))
            .ToArray();
    }

    /// <summary>
    ///     Adds the channels and the access of their identity to a scope, and can hide the origin lookup.
    /// </summary>
    private sealed class Services : IServiceProvider
    {
        private readonly ScimFileLab _lab;
        private readonly IServiceProvider _scope;

        internal Services(
            IServiceProvider scope,
            ScimFileLab lab
        )
        {
            _scope = scope;
            _lab = lab;
        }

        public object? GetService(
            Type serviceType
        )
        {
            if (serviceType == typeof(IScimProvisioningAccessResolver))
            {
                return _lab._hostResolver
                    ? new Access(_lab)
                    : null;
            }

            if (serviceType == typeof(ScimSearchRateOptions))
            {
                return _lab.SearchRate;
            }

            if (serviceType == typeof(IOptions<ScimChannelConfiguration>)
                || serviceType == typeof(ScimChannelRegistry))
            {
                return s_channelServices.Value.GetService(serviceType);
            }

            return serviceType == typeof(IScimFieldOriginLookup) && !_lab.RecordsOrigins
                ? null
                : _scope.GetService(serviceType);
        }
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private readonly ScimFileLab _lab;

        internal Access(
            ScimFileLab lab
        )
        {
            _lab = lab;
        }

        public async ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            if (operation == ScimProvisioningOperation.Create
                && Interlocked.Increment(ref _lab._creations) == _lab.StopAtCreation)
            {
                await _lab._stop.CancelAsync();
            }

            await _lab.BeforeAccess(operation, cancellationToken);

            return new ScimProvisioningAccess(
                s_hostScope,
                s_service,
                _ => true,
                _lab.CanReadField,
                _lab.CanWriteField,
                _lab.SearchPageSize is { } size
                    ? new ScimSearchGrant(
                        null,
                        "file-lab",
                        new ScimSearchOptions
                        {
                            DefaultPageSize = size,
                            MaximumPageSize = size,
                        })
                    : null);
        }
    }
}
