namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchOperation
{
    private const string KeyMediaType = "application/scim+json";

    /// <summary>
    ///     Authorizes the key searches of a channel write again and binds them to the write, so that the store
    ///     resolves the keys inside its transaction in the view the channel search has now.
    /// </summary>
    /// <param name="context">The context of the write.</param>
    /// <param name="binding">The keys the write was resolved by.</param>
    /// <param name="write">The access of the write, whose tenant and source the keys must share.</param>
    /// <param name="cancellationToken">Cancels the authorization.</param>
    internal static async Task<ScimKeyBinding> BindKeysAsync(
        ScimOperationContext context,
        ScimKeyBinding binding,
        ScimProvisioningAccess write,
        CancellationToken cancellationToken
    )
    {
        var resolver = ScimChannelAccessResolver.For(context.Services, context.ChannelId, context.Input);
        Dictionary<string, ScimIdentitySearchRequest> views = new(StringComparer.Ordinal);
        foreach (var (type, key) in binding
            .Keys
            .DistinctBy(item => item.Type.Name, StringComparer.Ordinal)
            .Select(item => (item.Type, item.Key))
            .ToArray())
        {
            var access = await resolver
                .ResolveAsync(context.Caller, type, ScimProvisioningOperation.Search, null, cancellationToken)
                .ConfigureAwait(false);

            if (!ScimSearchPrerequisites.CanSearch(access, type))
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
            }

            // WHY: In another tenant or source the key selects other resources than the write can reach.
            if (access.Scope.TenantId != write.Scope.TenantId
                || access.Scope.SourceId != write.Scope.SourceId)
            {
                throw ScimKeyBindingException.Moved();
            }

            await access
                .EnsureProfileAsync(context.Services, cancellationToken)
                .ConfigureAwait(false);

            access = access
                .WithResolvableKey(key.Names)
                .WithReferenceCatalog(context.Catalog);

            views.Add(
                type.Name,
                KeyView(
                    new GrantedType(type, access.BindDisclosure(context.Services, type), access.EffectiveSearchGrant),
                    [ScimAttributeNames.Id, key.Path]));
        }

        return binding.WithViews(views);
    }

    /// <summary>Builds the search of a granted type that returns the id and the key of its matches.</summary>
    private static ScimIdentitySearchRequest KeyView(
        GrantedType item,
        string[] attributes
    )
    {
        var access = item.Access;
        var projection = new ScimResourceProjection(item.Type, access.CanReadSchema, access.CanReadField, attributes);

        return new ScimIdentitySearchRequest(
            access.Scope,
            item.Type,
            null,
            null,
            false,
            1,
            0,
            false,
            null,
            projection.AllowsField,
            item.Grant.AllowedIds,
            CanReadSchema: projection.AllowsSchema,
            VersionVariant: ScimProvisioningSelection.Variant(item.Type, access, projection, KeyMediaType),
            FieldVariants: FieldVariants(item, attributes, null, KeyMediaType, []))
        {
            IncludeInSnapshot = projection.IncludesField,
        };
    }
}
