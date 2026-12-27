using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Writes, reads and searches users as one configured channel through the store and the pipeline.</summary>
internal static class ScimChannelHarness
{
    private static readonly ScimProvisioningScope s_tenant = new("channels", "source", "client");

    internal static ScimProvisioningScope Scope(
        ScimTestChannelFields fields,
        string channel
    ) => s_tenant.WithChannel(channel, fields.Fields);

    internal static async Task<ScimResourceSnapshot> CreateAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string body,
        CancellationToken cancellationToken,
        ScimResourceTypeDefinition? type = null
    )
    {
        await using var setup = host.Provider.CreateAsyncScope();

        return await Service(setup)
            .CreateAsync(
                scope,
                type ?? ScimIdentityResourceTypes.User,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), type ?? ScimIdentityResourceTypes.User),
                cancellationToken);
    }

    internal static async Task<ScimResourceSnapshot> PatchAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        string patch,
        CancellationToken cancellationToken,
        ScimResourceTypeDefinition? type = null
    )
    {
        await using var write = host.Provider.CreateAsyncScope();

        return await Service(write)
            .PatchAsync(
                scope,
                type ?? ScimIdentityResourceTypes.User,
                id,
                ScimPatchParser.Parse(Encoding.UTF8.GetBytes(patch), type ?? ScimIdentityResourceTypes.User),
                null,
                cancellationToken);
    }

    internal static async Task<ScimResourceSnapshot> ReplaceAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        string body,
        CancellationToken cancellationToken,
        ScimResourceTypeDefinition? type = null
    )
    {
        await using var write = host.Provider.CreateAsyncScope();

        return await Service(write)
            .ReplaceAsync(
                scope,
                type ?? ScimIdentityResourceTypes.User,
                id,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), type ?? ScimIdentityResourceTypes.User),
                null,
                cancellationToken);
    }

    internal static async Task<ScimResourceSnapshot> GetAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken,
        ScimResourceTypeDefinition? type = null
    )
    {
        await using var read = host.Provider.CreateAsyncScope();

        return await Service(read)
                .GetAsync(scope, type ?? ScimIdentityResourceTypes.User, id, cancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");
    }

    internal static string Id(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty(ScimAttributeNames.Id)
            .GetString()
        ?? throw new InvalidOperationException("The user has no id.");

    internal static string? Text(
        ScimResourceSnapshot snapshot,
        string name
    ) => snapshot.Resource.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;

    internal static string Meta(
        ScimResourceSnapshot snapshot,
        string name
    ) => snapshot
            .Resource
            .GetProperty(ScimAttributeNames.Meta)
            .GetProperty(name)
            .GetString()
        ?? throw new InvalidOperationException("The meta attribute is missing.");

    /// <summary>Runs one single-resource operation of the channel through the transport-free pipeline.</summary>
    internal static async Task<ScimResourceOperationOutcome> ExecuteAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string method,
        string id,
        string body,
        ScimConditionFields conditions,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();

        return await ExecuteAsync(
            new Services(operation.ServiceProvider, scope),
            scope,
            method,
            id,
            body,
            conditions,
            cancellationToken);
    }

    /// <summary>
    ///     Runs one single-resource operation of the channel with services that also configure its channels.
    /// </summary>
    internal static async Task<ScimResourceOperationOutcome> ExecuteAsync(
        IServiceProvider services,
        ScimProvisioningScope scope,
        string method,
        string id,
        string body,
        ScimConditionFields conditions,
        CancellationToken cancellationToken
    )
    {
        var context = new ScimOperationContext(Caller(), services, method)
        {
            Catalog = new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
            ChannelId = scope.ChannelId,
        };

        var request = new ScimResourceOperationRequest
        {
            Type = ScimIdentityResourceTypes.User,
            Id = id,
            MediaType = "application/scim+json",
            Conditions = conditions,
            Admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System),
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            ReadSelection = () => (null, null),
            ReadBodyAsync = _ => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(body)),
            ResponseStarted = () => false,
        };

        return await ScimResourceOperation.ExecuteAsync(context, request, cancellationToken);
    }

    /// <summary>
    ///     Searches the users of the channel through the transport-free pipeline and returns the ids in order.
    /// </summary>
    internal static async Task<string[]> SearchAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string filter,
        string? sortBy,
        CancellationToken cancellationToken
    )
    {
        var users = await SearchUsersAsync(host, scope, filter, sortBy, "userName", cancellationToken);

        return users
            .Select(user => user
                    .GetProperty(ScimAttributeNames.Id)
                    .GetString()
                ?? string.Empty)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Searches the users of the channel and returns the meta.version each result carries.</summary>
    internal static async Task<string[]> SearchVersionsAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string filter,
        CancellationToken cancellationToken
    )
    {
        var users = await SearchUsersAsync(host, scope, filter, null, "meta.version", cancellationToken);

        return users
            .Select(user => user
                    .GetProperty(ScimAttributeNames.Meta)
                    .GetProperty(ScimAttributeNames.Version)
                    .GetString()
                ?? string.Empty)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Searches the users of the channel and returns each result with the requested attributes.</summary>
    internal static async Task<JsonElement[]> SearchUsersAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string filter,
        string? sortBy,
        string attributes,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();
        var context =
            new ScimOperationContext(Caller(), new Services(operation.ServiceProvider, scope), ScimHttpMethods.Get)
            {
                Catalog = new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
                ChannelId = scope.ChannelId,
            };

        List<KeyValuePair<string, string>> query =
        [
            KeyValuePair.Create(ScimMessageMembers.Filter, filter),
            KeyValuePair.Create(ScimMessageMembers.Attributes, attributes),
        ];

        if (sortBy is not null)
        {
            query.Add(KeyValuePair.Create(ScimMessageMembers.SortBy, sortBy));
        }

        var request = new ScimSearchOperationRequest
        {
            Path = ScimIdentityResourceTypes.User.Endpoint,
            Types = [ScimIdentityResourceTypes.User],
            MaximumBodyBytes = 64 * 1024,
            IsPost = false,
            MediaType = "application/scim+json",
            MaximumRequestTargetBytes = 8 * 1024,
            UriFilters = null,
            Conditions = ScimConditionFields.None,
            ReadCursorBudget = (_, maximumCursorBytes) => maximumCursorBytes,
            ReadBodyAsync = (_, _) => throw new InvalidOperationException("A GET search has no body."),
            ReadQuery = () => query,
            ReadProjection = (_, values) => ScimSearchRequest.SplitProjection(values),
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            Admission = () => new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System),
            ResponseStarted = () => false,
        };

        var outcome = await ScimSearchOperation.ExecuteAsync(context, request, cancellationToken);
        using var page = JsonDocument.Parse(outcome.Body);

        return page
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(user => user.Clone())

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Reads the stored origins of the fields of one user as field and channel.</summary>
    internal static async Task<string[]> OriginsAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var db = host.CreateSearchContext(new ScimQueryObserver());
        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);
        var rows = await db
            .Set<ScimFieldOriginRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == key)
            .Select(row => row.Field + "=" + row.ChannelId)
            .ToListAsync(cancellationToken);

        return rows
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static IScimResourceService Service(
        AsyncServiceScope scope
    ) => scope.ServiceProvider.GetRequiredService<IScimResourceService>();

    private static ClaimsPrincipal Caller() => new(
        new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));

    /// <summary>
    ///     The services of one channel operation: the host's scope with the configured channels and the host's access
    ///     decision.
    /// </summary>
    private sealed class Services : IServiceProvider
    {
        private readonly Access _access;
        private readonly IServiceProvider _channels;
        private readonly IServiceProvider _scope;

        internal Services(
            IServiceProvider scope,
            ScimProvisioningScope channel
        )
        {
            _scope = scope;
            _access = new Access(channel);
            _channels = ScimTestChannelFields.ServicesOf(
                channel.ChannelFields
                ?? throw new InvalidOperationException("The pipeline runs as a configured channel."));
        }

        public object? GetService(
            Type serviceType
        ) => ScimTestChannels.IsChannelService(serviceType)
            ? _channels.GetService(serviceType)
            : serviceType == typeof(IScimProvisioningAccessResolver)
            || serviceType == typeof(IScimDiscoveryAccessResolver)
                ? _access
                : _scope.GetService(serviceType);
    }

    private sealed class Access : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
    {
        private readonly ScimProvisioningScope _scope;

        internal Access(
            ScimProvisioningScope scope
        )
        {
            _scope = scope;
        }

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                _scope.TenantId,
                _scope.SourceId,
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.User]));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                _scope,
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                (_, _) => true));
    }
}
