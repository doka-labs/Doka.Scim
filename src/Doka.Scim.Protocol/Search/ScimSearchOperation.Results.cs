namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchOperation
{
    /// <summary>
    ///     Builds one store request per granted type with the projection of each type and of every restricted field
    ///     profile.
    /// </summary>
    private static ( List<ScimIdentitySearchRequest> Requests, Dictionary<string, ScimResourceProjection> Projections,
        Dictionary<(string Type, string Id), ScimResourceProjection> ObjectProjections) BuildRequests(
            GrantedType[] ordered,
            GrantedType primary,
            ScimSearchRequest request,
            ScimSearchOptions options,
            string mediaType,
            ScimSearchPosition? position,
            bool backward
        )
    {
        var cursor = request.Method == ScimPaginationMethod.Cursor;
        var beyondRange = !cursor && request.StartIndex > long.MaxValue;
        var projections = new Dictionary<string, ScimResourceProjection>(StringComparer.Ordinal);
        Dictionary<(string Type, string Id), ScimResourceProjection> objectProjections = [];
        List<ScimIdentitySearchRequest> requests = [];
        foreach (var item in ordered)
        {
            var access = item.Access;
            var projection = new ScimResourceProjection(
                item.Type,
                access.CanReadSchema,
                access.CanReadField,
                request.Attributes,
                request.ExcludedAttributes);

            projections.Add(item.Type.Name, projection);
            var variants = FieldVariants(
                item,
                request.Attributes,
                request.ExcludedAttributes,
                mediaType,
                objectProjections);

            requests.Add(
                new ScimIdentitySearchRequest(
                    access.Scope,
                    item.Type,
                    request.Filter,
                    request.SortBy,
                    request.Descending,
                    cursor || beyondRange
                        ? 1
                        : (long)request.StartIndex,
                    beyondRange
                        ? 0
                        : request.Count,
                    true,
                    position,
                    projection.AllowsField,
                    item.Grant.AllowedIds,
                    backward,
                    projection.AllowsSchema,
                    cursor
                        ? primary.Grant.CursorEstimator
                        : null,
                    ScimProvisioningSelection.Variant(item.Type, access, projection, mediaType),
                    variants,
                    options.MaximumMatchingResources)
                {
                    IncludeInSnapshot = projection.IncludesField,
                    ManagerDisplayTargets = item.Grant.ManagerDisplayTargets,
                });
        }

        return (requests, projections, objectProjections);
    }

    private static List<ScimSearchFieldVariant> FieldVariants(
        GrantedType item,
        IReadOnlyList<string>? attributes,
        IReadOnlyList<string>? excludedAttributes,
        string mediaType,
        Dictionary<(string Type, string Id), ScimResourceProjection> objectProjections
    )
    {
        var access = item.Access;
        List<ScimSearchFieldVariant> variants = [];
        var fieldProfiles = item.Grant.FieldProfiles;

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < fieldProfiles.Length; i++)
        {
            var profile = fieldProfiles[i];
            var restricted = new ScimResourceProjection(
                item.Type,
                schema => access.CanReadSchema(schema) && profile.AllowsSchema(schema),
                (schema, field) => access.CanReadField(schema, field) && profile.AllowsField(schema, field),
                attributes,
                excludedAttributes);

            foreach (var id in profile.Ids)
            {
                objectProjections.Add((item.Type.Name, id), restricted);
            }

            variants.Add(
                new ScimSearchFieldVariant(
                    profile.Ids,
                    restricted.AllowsSchema,
                    restricted.AllowsField,
                    ScimProvisioningSelection.Variant(item.Type, access, restricted, mediaType)));
        }

        return variants;
    }

    /// <summary>
    ///     Replaces an estimated or unknown total of a first cursor page with the number of its rows when no page
    ///     follows, because the page then holds every match.
    /// </summary>
    private static ScimIdentityPage WithExactTotal(
        ScimIdentityPage page,
        int count
    ) => count > 0 && page is { Next: null, CountEvidence: { } evidence } && page.TotalResults == evidence.Value
        ? page with
        {
            TotalResults = page.Resources.Count,
            CountEvidence = null,
        }
        : page;

    /// <summary>Rejects a page whose counts, cursor boundaries, snapshots or identities are inconsistent.</summary>
    private static void CheckPage(
        ScimIdentityPage page,
        ScimIdentitySearchRequest first,
        ScimSearchOptions options,
        bool cursor,
        bool continuing,
        GrantedType primary
    )
    {
        var totalMissing = page.TotalResults is null
            && (options.RequireCursorTotal || !cursor || page.CountEvidence is not { Value: null });

        if (totalMissing)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The required result count is unavailable.");
        }

        if (cursor
            && !continuing
            && first.Count > 0
            && page.CountEvidence is null
            && page.TotalResults is { } exactTotal)
        {
            var hasMore = page.Resources.Count < exactTotal;
            if (hasMore != page.Next is not null)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The first cursor page conflicts with the exact result count.");
            }
        }

        if (page.Resources.Count > first.Count
            || page.TotalResults is < 0
            || (page.CountEvidence is { } evidence
                && (!cursor
                    || (evidence.Value.HasValue && primary.Grant.CursorEstimator is null)
                    || page.TotalResults != evidence.Value))
            || page is { TotalResults: 0, Resources.Count: > 0 }
            || (page.CountEvidence is null && page.TotalResults < page.Resources.Count))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The search provider returned inconsistent page data.");
        }

        if (page.Resources.Count != (page.Snapshots?.Count ?? 0))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The complete search representation is unavailable.");
        }

        if (page.Resources.Count > 1)
        {
            var ids = new HashSet<string>(page.Resources.Count, StringComparer.Ordinal);
            var resources = page.Resources;

            // WHY: Index access avoids the enumerator behind the list interface.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < resources.Count; i++)
            {
                var row = resources[i];
                if (!ids.Add(row.Id))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "The search provider returned a duplicate resource.");
                }
            }
        }
    }

    /// <summary>
    ///     Counts the credential comparisons of the filter and detects a sensitive value in a filter of the URI,
    ///     which then counts as rejected candidates.
    /// </summary>
    private static (int Candidates, bool SensitiveUri, int RejectedUriCandidates) PasswordCandidates(
        int? uriFilters,
        ScimSearchRequest request,
        GrantedType[] ordered
    )
    {
        var candidates = ordered.Max(item => ScimPasswordCandidates.Count(request.Filter, item.Type));
        var sensitiveUri = false;
        var rejectedUriCandidates = 0;
        if (uriFilters is { } uriFilterCount)
        {
            var expression = request.OverriddenUriFilter ?? request.Filter;
            if (expression is not null
                && ordered.Any(item => ScimSearchPrivacy.ContainsSensitiveValue(
                    expression,
                    item.Type,
                    item.Grant,
                    item.Access.CompatibilityProfile)))
            {
                sensitiveUri = true;
                rejectedUriCandidates = uriFilterCount
                    * ordered.Max(item => ScimPasswordCandidates.Count(expression, item.Type));
            }
        }

        return (candidates, sensitiveUri, rejectedUriCandidates);
    }

    private static ScimSearchCursors CreateCursors(
        ScimOperationContext context,
        ScimSearchOperationRequest operation
    ) => new(
        context.Services.GetService<IDataProtectionProvider>() ?? throw CursorUnavailable(),
        context.Services.GetService<IScimCursorStateStore>() ?? throw CursorUnavailable(),
        context.Services.GetService<TimeProvider>() ?? TimeProvider.System,
        operation.IsKeyRevoked);

    private static ScimProtocolException CursorUnavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The configured cursor verification service is unavailable.");
}
