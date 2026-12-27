using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Auditing;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Patch;
using Microsoft.Extensions.Options;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A host inventory with a main file channel, an extra file channel and the access of their identity, run
///     through the transport-free SCIM operations on one test database.
/// </summary>
internal sealed partial class ScimFileLab : IAsyncDisposable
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

    private static readonly string[] s_patchSchemas = [ScimMessageUris.PatchOp];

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
                new ScimChannelResourceGrant("User", s_userFields, ["password", .. s_userFields], Ranks(1)),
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

    private static readonly Lazy<ServiceProvider> s_channelServices = new(() => ChannelServices(s_channels));

    private readonly ScimLocalAdmission _admission = new(new ScimAdmissionOptions(), TimeProvider.System);
    private readonly ServiceProvider _channels;
    private readonly ScimAdapterHost _host;
    private readonly bool _hostResolver;
    private readonly ScimProvisioningScope _scope;
    private readonly CancellationTokenSource _stop = new();
    private int _creations;

    private ScimFileLab(
        ScimAdapterHost host,
        bool hostResolver,
        ServiceProvider channels,
        ScimAccessRecorder audit
    )
    {
        Audit = audit;
        _host = host;
        _channels = channels;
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

    /// <summary>Sets the only pagination method of the channel identity, or null when both are offered.</summary>
    internal ScimPaginationMethod? OnlyPagination { get; set; }

    /// <summary>Gets or sets whether the channel identity may send a filter and a sort order.</summary>
    internal bool OffersFilterAndSort { get; set; } = true;

    /// <summary>Gets or sets the estimator of the cursor totals, or null for the exact count.</summary>
    internal IScimSearchTotalEstimator? CursorEstimator { get; set; }

    /// <summary>Gets or sets whether the host offers the field origins that the store records.</summary>
    internal bool RecordsOrigins { get; set; } = true;

    /// <summary>
    ///     Gets or sets the authorization of a creation, counted from one, at which every run is cancelled.
    /// </summary>
    internal int? StopAtCreation { get; set; }

    /// <summary>Gets the access observations of the host.</summary>
    internal ScimAccessRecorder Audit { get; }

    public async ValueTask DisposeAsync()
    {
        _stop.Dispose();
        if (_channels != s_channelServices.Value)
        {
            await _channels.DisposeAsync();
        }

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
        bool hostResolver = true,
        Action<IServiceCollection>? configureServices = null,
        ScimDeliveryProfile? delivery = null,
        bool sharedWriters = false
    )
    {
        var audit = new ScimAccessRecorder();
        var host = await ScimAdapterHost.StartAsync(
            database,
            _ => { },
            builder =>
            {
                if (interceptor is not null)
                {
                    builder.AddInterceptors(interceptor);
                }
            },
            cancellationToken,
            services =>
            {
                Extend(services, audit, configureServices);
                if (delivery is not null)
                {
                    services.AddScoped<IScimResourceMapping<ScimAdapterContext>>(_
                        => new ScimDeliveryMapping<ScimAdapterContext>(delivery));
                }
            });

        return new ScimFileLab(
            host,
            hostResolver,
            sharedWriters
                ? ChannelServices(SharedWriters)
                : s_channelServices.Value,
            audit);
    }

    /// <summary>
    ///     Starts the host again on the database of an earlier one, with a configuration that lacks a channel.
    /// </summary>
    internal static async Task<ScimFileLab> RestartWithoutAsync(
        ScimTestDatabase database,
        string removedChannel,
        CancellationToken cancellationToken,
        Action<IServiceCollection>? configureServices = null
    )
    {
        var audit = new ScimAccessRecorder();
        var host = await ScimAdapterHost.StartAsync(
            database,
            _ => { },
            _ => { },
            cancellationToken,
            services => Extend(services, audit, configureServices),
            createTables: false);

        return new ScimFileLab(
            host,
            true,
            ChannelServices(s_channels.Where(channel => channel.Id != removedChannel)),
            audit);
    }

    private static void Extend(
        IServiceCollection services,
        ScimAccessRecorder audit,
        Action<IServiceCollection>? configureServices
    )
    {
        services.AddSingleton<IScimAccessAudit>(audit);
        configureServices?.Invoke(services);
    }

    private static ServiceProvider ChannelServices(
        IEnumerable<ScimChannel> configured
    ) => new ServiceCollection()
        .AddLogging()
        .AddScimChannels(
            Catalog,
            channels =>
            {
                channels.ServiceBase = s_service;
                foreach (var channel in configured)
                {
                    channels.Add(channel);
                }
            })
        .BuildServiceProvider();

    /// <summary>Calls the services of the store inside the process of the host, without a request or a file.</summary>
    internal async Task<TResult> CallAsync<TResult>(
        Func<IServiceProvider, ScimProvisioningScope, Task<TResult>> call
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();

        return await call(scope.ServiceProvider, _scope.WithServiceBase(s_service));
    }

    private static Dictionary<string, int> Ranks(
        int rank
    ) => s_userFields.ToDictionary(field => field, _ => rank, StringComparer.Ordinal);

    /// <summary>Runs a file through the given channel definition, under a random run id unless one is given.</summary>
    internal async Task<ScimSourceSyncReport> RunAsync(
        ScimFileChannel channel,
        ScimSourceSnapshot snapshot,
        ScimSourceSyncMode mode,
        CancellationToken cancellationToken,
        string? runId = null,
        ScimFieldRemovalRelease? release = null
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "importer")], "job"));
        var host = new ScimFileRunHost(caller, new Services(scope.ServiceProvider, this), Catalog, _admission)
        {
            RunId = runId
                ?? Guid
                    .NewGuid()
                    .ToString("N"),
            FieldRemovalRelease = release,
        };

        using var run = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);

        return await channel.RunAsync(host, snapshot, mode, run.Token);
    }

    /// <summary>Opens an application scope of the host.</summary>
    internal AsyncServiceScope CreateScope() => _host.CreateScope();

    /// <summary>Lists the journal entries of the inventory in the order of their changes.</summary>
    internal async Task<IReadOnlyList<ScimJournalEntry>> ReadJournalAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Where(row => row.SourceId == _scope.SourceId)
            .OrderBy(row => row.ChangedUtcTicks)
            .ThenBy(row => row.Revision)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Delivers one stored message of the profile to the target, as the delivery worker does.</summary>
    internal async Task<ScimDeliveryProgress> DispatchAsync(
        ScimDeliveryProfile profile,
        IScimTargetReceiver receiver,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var dispatcher = new EfScimDeliveryDispatcher<ScimAdapterContext>(
            scope.ServiceProvider.GetRequiredService<EfScimStore<ScimAdapterContext>>(),
            profile,
            receiver,
            TimeProvider.System,
            new ScimDeliveryOptions());

        return await dispatcher.DispatchAsync(cancellationToken);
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

    /// <summary>Gives a Group another name and key and keeps its members, as a SCIM client would.</summary>
    internal async Task RenameGroupAsync(
        string id,
        string displayName,
        string externalId,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        value = new
                        {
                            displayName,
                            externalId,
                        },
                    },
                },
            });

        await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .PatchAsync(
                _scope.WithServiceBase(s_service),
                ScimIdentityResourceTypes.Group,
                id,
                ScimPatchParser.Parse(body, ScimIdentityResourceTypes.Group),
                null,
                cancellationToken);
    }

    /// <summary>Replaces a User through the store, as a SCIM client of the inventory would.</summary>
    internal async Task ReplaceUserAsync(
        string id,
        string json,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .ReplaceAsync(
                _scope.WithServiceBase(s_service),
                UserType,
                id,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), UserType),
                null,
                cancellationToken);
    }

    /// <summary>Deletes a User through the store, as another writer of the inventory would.</summary>
    internal async Task DeleteUserAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .DeleteAsync(_scope.WithServiceBase(s_service), UserType, id, null, cancellationToken);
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
                return _lab._channels.GetService(serviceType);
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
                            AllowCursor = _lab.OnlyPagination != ScimPaginationMethod.Offset,
                            AllowOffset = _lab.OnlyPagination != ScimPaginationMethod.Cursor,
                            AllowFilter = _lab.OffersFilterAndSort,
                            AllowSort = _lab.OffersFilterAndSort,
                        })
                    {
                        CursorEstimator = _lab.CursorEstimator,
                    }
                    : null);
        }
    }
}
