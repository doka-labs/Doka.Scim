namespace Doka.Scim.Protocol.Async;

internal sealed record ScimAsyncReferenceCatalog(
    string Key,
    string? Route,
    bool FromBulkDiscovery
)
{
    internal static ScimProvisioningAccess? BindForAcceptance(
        ScimProvisioningAccess access,
        ScimAsyncGrant grant
    )
    {
        var granted = grant.Scope.EffectiveReferenceTypes;
        if (granted.IsEmpty)
        {
            return access;
        }

        var current = access.Scope.EffectiveReferenceTypes;
        if (current.IsEmpty)
        {
            return access.WithReferenceCatalog(new ScimResourceCatalog(granted));
        }

        return current == granted || ScimScopedKey.ForCatalog(current) == ScimScopedKey.ForCatalog(granted)
            ? access
            : null;
    }

    /// <summary>Captures the reference catalog the request is accepted under, with the route that mounts it.</summary>
    /// <param name="context">The operation, whose catalog is the one mounted at the endpoint that serves it.</param>
    /// <param name="route">The route pattern of that endpoint, or null when the channel has no stable route.</param>
    /// <param name="access">The access the request is accepted under.</param>
    /// <param name="bulk">Whether the request is a part of a Bulk request.</param>
    internal static ScimAsyncReferenceCatalog Capture(
        ScimOperationContext context,
        string? route,
        ScimProvisioningAccess access,
        bool bulk
    )
    {
        var key = ScimScopedKey.ForCatalog(access.Scope.MembershipTypes);
        if (!access.Scope.ReferenceTypes.IsEmpty)
        {
            return new ScimAsyncReferenceCatalog(key, null, false);
        }

        var mounted = context.Catalog is not null;
        if (mounted && route is null)
        {
            throw new InvalidOperationException("The SCIM route has no stable pattern.");
        }

        return new ScimAsyncReferenceCatalog(
            key,
            mounted || bulk
                ? route
                : null,
            bulk && !mounted);
    }

    internal static async Task<(bool Matches, ScimResourceCatalog? Catalog)> ResolveAsync(
        IServiceProvider services,
        ScimAsyncRouteCatalogs routes,
        ClaimsPrincipal? caller,
        ScimProvisioningScope source,
        ScimAsyncGrant grant,
        ScimAsyncData data,
        ScimAsyncIntent intent,
        CancellationToken cancellationToken
    )
    {
        var original = data.ReferenceCatalog;
        ScimResourceCatalog? catalog = null;
        if (original.Route is { } route
            && !TryFindMounted(routes(services, route, MountMethod(intent)), original, out catalog))
        {
            return default;
        }

        if (catalog is null
            && original.FromBulkDiscovery)
        {
            if (caller is null)
            {
                return default;
            }

            var discovery = await ScimChannelDiscoveryResolver
                .For(services, data.ChannelId, ScimChannelKind.Scim)
                .ResolveAsync(caller, ScimDiscoveryEndpoint.ServiceProviderConfig, cancellationToken)
                .ConfigureAwait(false);

            if (discovery is null
                || discovery.TenantId != source.TenantId
                || discovery.SourceId != source.SourceId
                || discovery.ServiceBase.AbsoluteUri != data.ServiceBase)
            {
                return default;
            }

            if (!discovery.ResourceTypes.IsEmpty)
            {
                catalog = new ScimResourceCatalog(discovery.ResourceTypes);
            }
        }

        return Match(grant, source, original, catalog);
    }

    /// <summary>Gets the method the original route served: the request's own, or POST for a Bulk part.</summary>
    private static string MountMethod(
        ScimAsyncIntent intent
    ) => intent.BatchSlot is null
        ? intent.Method
        : ScimHttpMethods.Post;

    /// <summary>
    ///     Finds the catalog mounted at the original route for the original method. Returns false when the route
    ///     is gone, mounts another catalog, or mounts none for a request that did not come from Bulk discovery.
    /// </summary>
    /// <param name="mounts">The catalog of every endpoint at the route for the method, in endpoint order.</param>
    /// <param name="original">The catalog the request was accepted under.</param>
    /// <param name="catalog">The mounted catalog, or null when no endpoint mounts one.</param>
    private static bool TryFindMounted(
        ScimResourceCatalog?[] mounts,
        ScimAsyncReferenceCatalog original,
        out ScimResourceCatalog? catalog
    )
    {
        catalog = null;
        foreach (var candidate in mounts)
        {
            if (candidate is not { } mounted)
            {
                continue;
            }

            if (ScimScopedKey.ForCatalog(mounted.ResourceTypes) != original.Key)
            {
                return false;
            }

            catalog = mounted;
        }

        return mounts.Length > 0 && (catalog is not null || original.FromBulkDiscovery);
    }

    /// <summary>
    ///     Compares the effective reference catalog of the current source and grant with the one the request was
    ///     accepted under.
    /// </summary>
    private static (bool Matches, ScimResourceCatalog? Catalog) Match(
        ScimAsyncGrant grant,
        ScimProvisioningScope source,
        ScimAsyncReferenceCatalog original,
        ScimResourceCatalog? catalog
    )
    {
        if (!grant.Scope.EffectiveReferenceTypes.IsEmpty)
        {
            var grantTypes = grant.Scope.EffectiveReferenceTypes;
            var currentTypes = !source.ReferenceTypes.IsEmpty
                ? source.ReferenceTypes
                : catalog?.ResourceTypes ?? source.EffectiveReferenceTypes;

            if (!currentTypes.IsEmpty
                && grantTypes != currentTypes
                && ScimScopedKey.ForCatalog(grantTypes) != ScimScopedKey.ForCatalog(currentTypes))
            {
                return default;
            }

            catalog ??= new ScimResourceCatalog(grantTypes);
        }

        var effective = !source.ReferenceTypes.IsEmpty
            ? source.ReferenceTypes
            : catalog?.ResourceTypes ?? source.MembershipTypes;

        return (ScimScopedKey.ForCatalog(effective) == original.Key, catalog);
    }
}
