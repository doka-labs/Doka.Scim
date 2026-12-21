namespace Doka.Scim.Protocol.Search;

/// <summary>
///     Resolves the search grants and effective pagination the discovery documents of a request describe.
/// </summary>
internal static class ScimSearchDiscovery
{
    /// <summary>Resolves the search grants of the caller, or null when no grant applies.</summary>
    /// <param name="context">The operation context of the discovery read.</param>
    /// <param name="discovery">The discovery access of the caller.</param>
    /// <param name="logger">Creates the logger for events of the given type; called only when one is logged.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    internal static async Task<List<(ScimResourceTypeDefinition Type, ScimSearchGrant Grant)>?> ResolveGrantsAsync(
        ScimOperationContext context,
        ScimDiscoveryAccess discovery,
        Func<Type, ILogger> logger,
        CancellationToken cancellationToken
    )
    {
        var services = context.Services;
        if (context.Caller.Identities.All(identity => !identity.IsAuthenticated)
            || !discovery.HasResourceCatalog
            || ScimChannelAccessResolver.Find(services, context.ChannelId, context.Input, true) is not { } resolver)
        {
            return null;
        }

        var grants = new List<(ScimResourceTypeDefinition, ScimSearchGrant)>();
        var resourceTypes = discovery.ResourceTypes;

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < resourceTypes.Length; i++)
        {
            var type = resourceTypes[i];
            if (!discovery.CanReadSchema(type.BaseSchema))
            {
                continue;
            }

            var access = await resolver
                .ResolveAsync(context.Caller, type, ScimProvisioningOperation.Search, null, cancellationToken)
                .ConfigureAwait(false);

            if (ScimSearchPrerequisites.CanSearch(access, type)
                && access.Scope.TenantId == discovery.TenantId
                && access.Scope.SourceId == discovery.SourceId
                && access.ServiceBase == discovery.ServiceBase)
            {
                await access
                    .EnsureProfileAsync(services, cancellationToken)
                    .ConfigureAwait(false);

                ScimSearchGrantOptions.Require(
                    () => logger(typeof(ScimSearchGrantOptions)),
                    type,
                    access.EffectiveSearchGrant);

                grants.Add((type, access.EffectiveSearchGrant));
            }
        }

        return grants;
    }

    /// <summary>Narrows the grants to the search options the binding can serve.</summary>
    /// <param name="context">The operation context of the discovery read.</param>
    /// <param name="discovery">The discovery access of the caller.</param>
    /// <param name="grants">The search grants of the caller.</param>
    /// <param name="logger">Creates the logger for events of the given type; called only when one is logged.</param>
    internal static List<ScimSearchOptions> EffectiveOptions(
        ScimOperationContext context,
        ScimDiscoveryAccess discovery,
        List<(ScimResourceTypeDefinition Type, ScimSearchGrant Grant)> grants,
        Func<Type, ILogger> logger
    )
    {
        var services = context.Services;
        var service = discovery.Capabilities;
        var options = new List<ScimSearchOptions>(grants.Count);
        var catalog = discovery.ResourceTypes.ToHashSet();

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < grants.Count; i++)
        {
            var (type, grant) = grants[i];
            if (!catalog.Contains(type)
                || !discovery.CanReadSchema(type.BaseSchema)
                || ScimSearchCapabilities.Effective(
                    () => logger(typeof(ScimSearchCapabilities)),
                    type.Name,
                    grant.Options,
                    service) is not { } usable
                || !ScimSearchPrerequisites.CanExecute(services, grant, false, ScimSearchPrerequisites.IsDevice(type)))
            {
                continue;
            }

            if (usable.AllowCursor
                && ScimSearchPrerequisites.MissingCursor(services)
                    .Length
                != 0)
            {
                if (!usable.AllowOffset)
                {
                    continue;
                }

                usable = usable with
                {
                    AllowCursor = false,
                    DefaultMethod = ScimPaginationMethod.Offset,
                };
            }

            options.Add(usable);
        }

        return options;
    }
}
