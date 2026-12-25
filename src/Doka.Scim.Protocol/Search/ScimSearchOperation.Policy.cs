namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchOperation
{
    private static bool CanContinue(
        GrantedType[] grants,
        string previous,
        Dictionary<string, GrantRevision> current
    )
    {
        var revisions = JsonSerializer.Deserialize<Dictionary<string, GrantRevision>>(previous);
        if (revisions is not null
            && grants.All(item => item.Grant.RetainAfterAuthorizationChange))
        {
            return true;
        }

        if (revisions is null
            || revisions
                .Keys
                .Except(grants.Select(item => item.Type.Name), StringComparer.Ordinal)
                .Any())
        {
            return false;
        }

        return grants.All(item => revisions.TryGetValue(item.Type.Name, out var old)
            ? current[item.Type.Name] == old
            || (old.Disclosure == current[item.Type.Name].Disclosure
                && old.Device == current[item.Type.Name].Device
                && item.Grant.PolicyRevision != old.Host
                && item.Grant.CanContinuePriorRevision?.Invoke(old.Host) == true)
            : item.Grant.CanContinuePriorRevision?.Invoke(null) == true);
    }

    private static Dictionary<string, GrantRevision> Revisions(
        IEnumerable<GrantedType> items,
        string? deviceRevision
    ) => items.ToDictionary(item => item.Type.Name, item => RevisionOf(item, deviceRevision), StringComparer.Ordinal);

    private static GrantRevision RevisionOf(
        GrantedType item,
        string? deviceRevision
    )
    {
        var inventory = Digest(
            new
            {
                Objects = item.Grant.AllowedIds?.Order(StringComparer.Ordinal),
                Relations = item.Access.Scope.RelatedIds?.Order(StringComparer.Ordinal),
                Fields = item.Grant.FieldProfiles.Select(profile => new
                {
                    profile.PolicyRevision,
                    Ids = profile.Ids.Order(StringComparer.Ordinal),
                }),
                ReadRights = ImplicitReadRights(item),
            });

        if (item.Grant.ManagerDisplayTargets is { } targets)
        {
            inventory = Digest(
                new
                {
                    inventory,
                    targets.Revision,
                });
        }

        return new GrantRevision(
            item.Grant.PolicyRevision,
            inventory,
            item.Type.BaseSchema.Id == ScimDeviceSchemas.Device.Id
            || item.Type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id
                ? deviceRevision
                : null,
            item.Access.DisclosureRevision);
    }

    // WHY: Without a host grant no host revision follows the caller's rights, so the readable fields themselves
    // join the revision. RFC 9865 section 5.2 asks that a permission change ends the cursors issued before it.
    // https://www.rfc-editor.org/rfc/rfc9865#section-5.2
    private static string[]? ImplicitReadRights(
        GrantedType item
    )
    {
        if (item.Access.SearchGrant is not null)
        {
            return null;
        }

        var scope = item.Access.Scope;

        return item
            .Type
            .Extensions
            .Select(extension => extension.Schema)
            .Prepend(item.Type.BaseSchema)
            .Where(schema => scope.CanReadSchema(schema.Id))
            .SelectMany(schema => schema
                .Attributes
                .SelectMany(attribute => attribute
                    .SubAttributes
                    .Select(child => attribute.Name + "." + child.Name)
                    .Prepend(attribute.Name))
                .Where(path => scope.CanReadField(schema.Id, path))
                .Select(path => schema.Id + ":" + path + ReadableTypes(item, schema.Id, path)))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Names the type values a channel may read of an attribute, or nothing when it may read all.</summary>
    private static string? ReadableTypes(
        GrantedType item,
        string schemaId,
        string path
    ) => ScimChannelElements.Types(item.Access.Scope, item.Type, schemaId, path, false) is { } types
        ? JsonSerializer.Serialize(types.Order(StringComparer.Ordinal))
        : null;

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The configured search operation is unavailable.");

    internal static ScimSearchOptions? CommonRootOptions(
        IReadOnlyList<(ScimSearchGrant Grant, ScimSearchOptions Options)> bindings
    )
    {
        if (bindings.Count == 0)
        {
            return null;
        }

        var cursor = bindings.All(binding => binding.Options.AllowCursor);
        var offset = bindings.All(binding => binding.Options.AllowOffset);
        if (!cursor
            && !offset)
        {
            return null;
        }

        ScimSearchOptions CommonMethods(
            ScimSearchOptions options
        ) => options with
        {
            AllowCursor = cursor,
            AllowOffset = offset,
            DefaultMethod = (cursor, offset) switch
            {
                (false, _) => ScimPaginationMethod.Offset,
                (_, false) => ScimPaginationMethod.Cursor,
                _ => options.DefaultMethod,
            },
        };

        var first = bindings[0];
        var common = CommonMethods(first.Options);
        var key = SettingsKey(first.Grant, common, includePageLimits: false);
        foreach (var binding in bindings.Skip(1))
        {
            if (SettingsKey(binding.Grant, CommonMethods(binding.Options), includePageLimits: false) != key)
            {
                return null;
            }
        }

        return common with
        {
            DefaultPageSize = bindings.Min(binding => binding.Options.DefaultPageSize),
            MaximumPageSize = bindings.Min(binding => binding.Options.MaximumPageSize),
            CursorLifetime = bindings.Min(binding => binding.Options.CursorLifetime),
        };
    }

    private static string SettingsKey(
        ScimSearchGrant grant,
        ScimSearchOptions policy,
        bool includePageLimits = true
    )
    {
        if (!ScimSearchPrerequisites.ValidConsistency(grant))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The configured search view requires a distinct contract identifier.");
        }

        return Digest(
            new
            {
                grant.RetainAfterAuthorizationChange,
                View = grant.Consistency?.ContractId ?? "live-keyset-v1",
                Estimator = grant.CursorEstimator?.ContractId,
                policy.DefaultMethod,
                policy.AllowCursor,
                policy.AllowOffset,
                policy.AllowPreviousCursor,
                policy.DefaultSortBy,
                policy.DefaultSortDescending,
                policy.AllowFilter,
                policy.AllowSort,
                policy.FilterLimits,
                policy.PageByteTarget,
                DefaultPageSize = includePageLimits
                    ? (int?)policy.DefaultPageSize
                    : null,
                MaximumPageSize = includePageLimits
                    ? (int?)policy.MaximumPageSize
                    : null,
                policy.MaximumMatchingResources,
                policy.AllowIdenticalDuplicates,
                Fields = policy.BodyPrecedenceFields.Order(StringComparer.OrdinalIgnoreCase),
                policy.MixedMethodPreference,
                policy.RequireCursorTotal,
            });
    }

    private static string Digest<T>(
        T value
    ) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record GrantRevision(
        string Host,
        string Inventory,
        string? Device,
        string? Disclosure
    );

    /// <summary>The search request with the pagination and cursor policy it is read and bound under.</summary>
    private sealed record SearchQuery(
        ScimSearchOptions Options,
        string Policy,
        ScimSearchRequest Request,
        int TokenBudget
    );

    private sealed record GrantedType(
        ScimResourceTypeDefinition Type,
        ScimProvisioningAccess Access,
        ScimSearchGrant Grant
    );
}
