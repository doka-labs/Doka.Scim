namespace Doka.Scim.Protocol.Discovery;

internal static partial class ScimDiscoveryOperation
{
    [LoggerMessage(
        4013,
        LogLevel.Error,
        "Discovery requested asynchronous completion on a provider that accepts no asynchronous requests. Register "
        + "an IScimAsyncAuthority with ScimAsyncOptions.Enabled, or configure the binding for synchronous requests.")]
    private static partial void AsyncModeUnavailable(
        ILogger logger
    );

    private static JsonObject? Schema(
        ScimDiscoveryAccess access,
        ScimSchemaDefinition schema
    )
    {
        if (!access.CanReadSchema(schema))
        {
            return null;
        }

        var document = ScimSchemaDocument.CreateAuthorized(
            schema,
            Location(access, ScimDiscoveryEndpoint.Schemas, schema.Id),
            path => access.CanReadAttribute(schema, path),
            path => access.CanReadAttribute(ScimDiscoverySchemas.Schema, path));

        if (document is not null
            && schema.Id == ScimIdentitySchemas.Group.Id)
        {
            ScimSchemaDocument.NameMemberTypes(document, access.ResourceTypes);
        }

        return document;
    }

    private static IEnumerable<JsonObject> ResourceTypes(
        ScimDiscoveryAccess access,
        string? id
    )
    {
        var resourceTypes = access.ResourceTypes;

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < resourceTypes.Length; i++)
        {
            var type = resourceTypes[i];
            if (id is not null
                && !string.Equals(type.Id, id, StringComparison.Ordinal))
            {
                continue;
            }

            var document = ScimResourceTypeDocument.Create(
                type,
                Location(access, ScimDiscoveryEndpoint.ResourceTypes, type.Id),
                access.CanReadSchema,
                path => access.CanReadAttribute(ScimDiscoverySchemas.ResourceType, path));

            if (document is not null)
            {
                yield return document;
            }
        }
    }

    private static Uri Location(
        ScimDiscoveryAccess access,
        ScimDiscoveryEndpoint endpoint,
        string? id
    )
    {
        var root = Location(access, endpoint.ToString());

        return id is null
            ? root
            : new Uri(string.Concat(root.AbsoluteUri, "/", Uri.EscapeDataString(id)));
    }

    private static Uri Location(
        ScimDiscoveryAccess access,
        string path
    ) => new(string.Concat(access.ServiceBase.AbsoluteUri.TrimEnd('/'), "/", path));

    private static JsonObject? ServiceConfiguration(
        ScimOperationContext context,
        ScimDiscoveryChannel? channel,
        ScimDiscoveryAccess access,
        List<(ScimResourceTypeDefinition Type, ScimSearchGrant Grant)>? searchGrants,
        ref bool reported
    )
    {
        var schema = ScimDiscoverySchemas.ServiceProviderConfig;
        JsonObject? configuration = null;
        if (access.CanReadSchema(schema)
            && access.Capabilities is { } capabilities)
        {
            var mode = capabilities.AsyncRequest;
            if (channel is { AsyncAccepted: false }
                && mode is ScimAsyncRequestModes.Request or ScimAsyncRequestModes.Long)
            {
                if (!reported)
                {
                    AsyncModeUnavailable(channel.Logger());
                    reported = true;
                }

                mode = ScimAsyncRequestModes.None;
            }
            else if (channel is { AsyncAccepted: true }
                && mode is null)
            {
                mode = context.Services.GetRequiredService<ScimAsyncOptions>()
                    .DefaultModeName;
            }

            var options = searchGrants is null
                ? null
                : ScimSearchDiscovery.EffectiveOptions(
                    context,
                    access,
                    searchGrants,
                    type => SearchLogger(context, channel, type));

            var paging = options is null
                ? null
                : ScimSearchCapabilities.DescribePagination(
                    options,
                    capabilities.Pagination,
                    (context.Services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow());

            configuration = capabilities.ToAuthorizedDocument(
                Location(access, ScimDiscoveryEndpoint.ServiceProviderConfig, null),
                path => access.CanReadAttribute(schema, path),
                mode,
                channel?.ResourceValidators
                ?? (channel?.ServesResourceItems() == true
                    ? true
                    : null),
                paging,
                channel is { HelpPage: true }
                    ? Location(access, ScimHelpOperation.Path)
                    : null);

            if (options is not null
                && configuration is not null)
            {
                var filter = configuration[ScimAttributeNames.Filter] as JsonObject
                    ?? throw new InvalidOperationException("A granted configuration carries its filter object.");

                filter[ScimAttributeNames.Supported] = options.Any(item => item.AllowFilter);

                // WHY: The schema requires a positive page bound even when no collection is searchable for the
                // caller; the service-level bound is the limit every search of this binding stays within.
                filter[ScimAttributeNames.MaxResults] = options.Count == 0
                    ? capabilities.MaxPageSize
                    : options.Max(item => item.MaximumPageSize);

                var sort = configuration[ScimAttributeNames.Sort] as JsonObject
                    ?? throw new InvalidOperationException("A granted configuration carries its sort object.");

                sort[ScimAttributeNames.Supported] = options.Any(item => item.AllowSort);
            }

            if (configuration is not null
                && access.ChannelOperations is { } operations)
            {
                Narrow(configuration, ScimAttributeNames.Bulk, operations, ScimChannelOperations.Bulk);
                Narrow(configuration, ScimAttributeNames.Patch, operations, ScimChannelOperations.Patch);
            }

            if (configuration?[ScimAttributeNames.Bulk] is JsonObject bulk)
            {
                var limits = ScimBulkOptions.EffectiveLimits(
                    context.Services.GetService<ScimBulkOptions>(),
                    capabilities);

                bulk[ScimAttributeNames.MaxOperations] = limits.Operations;
                bulk[ScimAttributeNames.MaxPayloadSize] =
                    channel?.BulkServerLimit() is { } server && server < limits.Bytes
                        ? (int)server
                        : limits.Bytes;
            }
        }

        return configuration;
    }

    /// <summary>Reports a capability as unsupported when the caller's channel does not list its operation.</summary>
    private static void Narrow(
        JsonObject configuration,
        string capability,
        ScimChannelOperations operations,
        ScimChannelOperations required
    )
    {
        if ((operations & required) == 0
            && configuration[capability] is JsonObject described)
        {
            described[ScimAttributeNames.Supported] = false;
        }
    }

    private static ILogger SearchLogger(
        ScimOperationContext context,
        ScimDiscoveryChannel? channel,
        Type type
    ) => channel?.SearchLogger?.Invoke(type)
        ?? context
            .Services
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger(type);
}
