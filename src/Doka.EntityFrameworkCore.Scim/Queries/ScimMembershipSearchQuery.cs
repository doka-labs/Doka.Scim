namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimMembershipSearchQuery
{
    internal static string[]? RelatedKeys(
        ScimProvisioningScope scope
    ) => scope
        .RelatedIds
        ?.Select(id => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id))
        .ToArray();

    internal static IQueryable<ScimMembershipSearchRow> Create(
        DbContext context,
        ScimIdentitySearchRequest request
    )
    {
        var scope = request.Scope;
        var digest = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        var targets = context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(r => r.InventoryDigest == digest);

        if (RelatedKeys(scope) is { } keys)
        {
            targets = targets.Where(t => keys.Contains(t.StorageKey));
        }

        var baseUri = scope.ServiceBase?.AbsoluteUri ?? string.Empty;
        var baseMatch = ScimIdentitySearchKeys.Match(baseUri);
        var order = ScimTextOrderOptions.Of(context);
        var schema = request.ResourceType.BaseSchema.Id;
        var relationship = ScimMembershipTarget.FieldForSchema(schema) ?? throw ScimSearchFields.Unsupported();
        var exactValue = IsExact(request.ResourceType, relationship, ScimAttributeNames.Value);
        var exactType = IsExact(request.ResourceType, relationship, ScimAttributeNames.Type);
        var edges = schema == ScimIdentitySchemas.Group.Id
            ? MemberEdges(context, targets, digest, exactValue, exactType)
            : GroupEdges(context, targets, digest, baseMatch, exactValue, exactType, order);

        var valueVisible = request.CanReadField(schema, relationship + ".value");
        var typeVisible = request.CanReadField(schema, relationship + ".type");
        var displayVisible = request.CanReadField(schema, relationship + ".display");
        var referenceVisible = request.CanReadField(schema, relationship + ".$ref");

        // WHY: Projection keeps an element if any readable leaf exists, including an empty string.
        edges = edges.Where(edge => (valueVisible && edge.ValueMatch != null)
            || (typeVisible && edge.TypeMatch != null)
            || (displayVisible && edge.DisplayMatch != null)
            || (referenceVisible && edge.Fragment != null));

        if (ScimChannelElements.Types(scope, request.ResourceType, schema, relationship, false) is { } readable)
        {
            // WHY: A membership of another type does not exist for the channel, so neither a filter nor a sort may
            // reach it.
            var exact = relationship == ScimAttributeNames.Members
                && ScimMembershipTypeKeys.IsExact(request.ResourceType);

            var granted = readable
                .SelectMany(value => exact
                    ? new[] { ScimIdentitySearchKeys.Match(value) }
                    : new[]
                    {
                        ScimIdentitySearchKeys.Match(value),
                        ScimIdentitySearchKeys.Match(ScimStringComparison.GetKey(value, false)),
                    })
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            edges = edges.Where(edge => edge.TypeMatch != null && granted.Contains(edge.TypeMatch));
        }

        request.ResourceType.TryResolveAttribute(null, relationship, ScimAttributeNames.Ref, out var reference);

        return Project(edges, scope, baseUri, relationship == ScimAttributeNames.Groups, reference, order);
    }

    private static bool IsExact(
        ScimResourceTypeDefinition type,
        string relationship,
        string leaf
    ) => type.TryResolveAttribute(null, relationship, leaf, out var field) && field.CaseExact == true;

    private static IQueryable<Edge> MemberEdges(
        DbContext context,
        IQueryable<ScimResourceRecord> targets,
        string digest,
        bool exactValue,
        bool exact
    )
    {
        return from edge in context
                .Set<ScimGroupMemberRecord>()
                .AsNoTracking()
            join target in targets on edge.MemberKey equals target.StorageKey
            where edge.InventoryDigest == digest
            select new Edge
            {
                OwnerKey = edge.GroupKey,
                Target = target,
                Position = edge.Position,
                ValueMatch = edge.Value == null
                    ? null
                    : exactValue
                        ? target.IdMatch
                        : target.MembershipValueMatch,
                ValueSort = edge.Value == null
                    ? null
                    : exactValue
                        ? target.IdSort
                        : target.MembershipValueSort,
                ValueBucket = exactValue
                    ? target.IdBucket
                    : target.MembershipValueBucket,
                DisplayMatch = edge.DisplayMatch,
                DisplaySort = edge.DisplaySort,
                TypeMatch = exact
                    ? edge.ExactTypeMatch
                    : edge.TypeMatch,
                TypeSort = exact
                    ? edge.ExactTypeSort
                    : edge.TypeSort,
                TypeBucket = exact
                    ? edge.ExactTypeBucket
                    : edge.TypeBucket,
                Fragment = edge.ReferenceFragment,
                DisplayBucket = edge.DisplayBucket,
            };
    }

    private static IQueryable<Edge> GroupEdges(
        DbContext context,
        IQueryable<ScimResourceRecord> targets,
        string digest,
        string baseMatch,
        bool exactValue,
        bool exactType,
        ScimTextOrder order
    )
    {
        var direct = ScimIdentitySearchKeys.Match(ScimCanonicalValues.Direct);
        var indirect = ScimIdentitySearchKeys.Match(ScimCanonicalValues.Indirect);
        var directSort = ScimIdentitySearchKeys.Sort(ScimCanonicalValues.Direct, exactType, order);
        var indirectSort = ScimIdentitySearchKeys.Sort(ScimCanonicalValues.Indirect, exactType, order);
        long directBucket = ScimIdentitySearchKeys.Bucket(directSort),
            indirectBucket = ScimIdentitySearchKeys.Bucket(indirectSort);

        return from edge in context
                .Set<ScimGroupAffiliationRecord>()
                .AsNoTracking()
            join target in targets on edge.GroupKey equals target.StorageKey
            where edge.InventoryDigest == digest
            select new Edge
            {
                OwnerKey = edge.MemberKey,
                Target = target,
                Position = 0,
                ValueMatch = exactValue
                    ? target.IdMatch
                    : target.MembershipValueMatch,
                ValueSort = exactValue
                    ? target.IdSort
                    : target.MembershipValueSort,
                ValueBucket = exactValue
                    ? target.IdBucket
                    : target.MembershipValueBucket,
                DisplayMatch = target.DisplayMatch,
                DisplaySort = target.DisplaySort,
                TypeMatch = edge.Direct
                    ? direct
                    : indirect,
                TypeSort = edge.Direct
                    ? directSort
                    : indirectSort,
                Fragment = baseMatch + target.MembershipPathMatch,
                DisplayBucket = target.DisplayBucket,
                TypeBucket = edge.Direct
                    ? directBucket
                    : indirectBucket,
            };
    }

    private static IQueryable<ScimMembershipSearchRow> Project(
        IQueryable<Edge> edges,
        ScimProvisioningScope scope,
        string baseUri,
        bool inverse,
        ScimAttributeDefinition? reference,
        ScimTextOrder order
    )
    {
        // WHY: Both directions have a validated local target. Their comparison prefix belongs to the source.
        var canonical = scope.ServiceBase is { } root
            ? root.GetLeftPart(UriPartial.Authority) + ScimServiceBase.ComparisonRoot(root, scope.MembershipTypes)
            : baseUri;

        var canonicalKey = ScimIdentitySearchKeys.Match(canonical);
        var prefix = ScimUriSortParts.FromText(canonical);
        var canonicalBucket = ScimIdentitySearchKeys.Bucket(prefix.Leading(order));
        var selectors = new ReferenceSelectors(canonicalKey, prefix, canonicalBucket, baseUri, order);
        foreach (var type in scope.MembershipTypes)
        {
            if (reference?.ReferenceTypes.Contains(type.Name) == true
                && (!Ascii.IsValid(type.Endpoint) || type.Endpoint.Contains('%', StringComparison.Ordinal)))
            {
                selectors.Rebase(type, canonical, baseUri, inverse);
            }
        }

        return edges.Select(selectors.Projection());
    }

    private static Expression<Func<Edge, T>> ForEndpoint<T>(
        Expression<Func<Edge, T>> fallback,
        string key,
        Expression<Func<Edge, T>> selected
    )
    {
        Expression<Func<Edge, bool>> applies = edge => edge.Target.EndpointKey == key;
        var edge = applies.Parameters[0];
        var choice = Expression.Condition(
            applies.Body,
            Expression.Invoke(selected, edge),
            Expression.Invoke(fallback, edge));

        return Expression.Lambda<Func<Edge, T>>(choice, edge);
    }

    private sealed class Edge
    {
        public required string OwnerKey { get; init; }
        public required ScimResourceRecord Target { get; init; }
        public int Position { get; init; }
        public string? ValueMatch { get; init; }
        public string? ValueSort { get; init; }
        public long ValueBucket { get; init; }
        public string? DisplayMatch { get; init; }
        public string? DisplaySort { get; init; }
        public string? TypeMatch { get; init; }
        public string? TypeSort { get; init; }
        public string? Fragment { get; init; }
        public long TypeBucket { get; init; }
        public long DisplayBucket { get; init; }
    }

    /// <summary>
    /// Selects the stored reference keys of an edge, rebased per endpoint where the stored collection path differs from
    /// its wire or comparison form.
    /// </summary>
    private sealed class ReferenceSelectors
    {
        private readonly ScimTextOrder _order;

        public ReferenceSelectors(
            string canonicalKey,
            ScimUriSortParts prefix,
            long canonicalBucket,
            string baseUri,
            ScimTextOrder order
        )
        {
            _order = order;
            Fragment = edge => edge.Fragment;
            Match = edge => edge.Fragment == null
                ? null
                : canonicalKey + edge.Target.MembershipPathMatch;

            Bucket = edge => edge.Fragment == null
                ? long.MinValue
                : baseUri == string.Empty
                    ? edge.Target.MembershipPathBucket
                    : canonicalBucket;

            if (order == ScimTextOrder.CodePoint)
            {
                Sort = edge => edge.Fragment == null
                    ? null
                    : prefix.Original + edge.Target.MembershipPathScalars + ScimUriSortParts.Terminator;

                return;
            }

            Sort = edge => edge.Fragment == null
                ? null
                : prefix.Primary
                + edge.Target.MembershipPathPrimary
                + "0000"
                + prefix.Secondary
                + edge.Target.MembershipPathSecondary
                + "0000"
                + prefix.Tertiary
                + edge.Target.MembershipPathTertiary
                + "0000"
                + prefix.Normalized
                + edge.Target.MembershipPathScalars
                + ScimUriSortParts.Terminator
                + prefix.Original
                + edge.Target.MembershipPathScalars;
        }

        private Expression<Func<Edge, long>> Bucket { get; set; }
        private Expression<Func<Edge, string?>> Fragment { get; set; }
        private Expression<Func<Edge, string?>> Match { get; set; }
        private Expression<Func<Edge, string?>> Sort { get; set; }

        public void Rebase(
            ScimResourceTypeDefinition type,
            string canonical,
            string baseUri,
            bool inverse
        )
        {
            var wire = type.Endpoint.Trim('/') + "/";
            var stored = new Uri("https://scim.invalid/" + wire).AbsolutePath.TrimStart('/');
            var comparable = ScimReferenceComparison.CollectionPrefix(type);
            if (wire == stored
                && comparable == stored)
            {
                return;
            }

            var endpointKey = ScimIdentityReservation.KeyFor(type.Name, type.BaseSchema.Id, type.Endpoint);
            var skip = ScimIdentitySearchKeys.Match(stored)
                .Length;

            if (inverse && wire != stored)
            {
                var raw = ScimIdentitySearchKeys.Match(baseUri + wire);
                Fragment = ForEndpoint(
                    Fragment,
                    endpointKey,
                    edge => string.Concat(
                        raw,
                        EF
                            .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathMatch))
                            .Substring(skip)));
            }

            if (comparable == stored)
            {
                return;
            }

            var expected = ScimIdentitySearchKeys.Match(canonical + comparable);
            Match = ForEndpoint(
                Match,
                endpointKey,
                edge => edge.Fragment == null
                    ? null
                    : string.Concat(
                        expected,
                        EF
                            .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathMatch))
                            .Substring(skip)));

            // WHY: The slash ends each collation prefix. Keep the existing escaped ID suffix at each level.
            var old = ScimUriSortParts.FromText(stored);
            var current = ScimUriSortParts.FromText(canonical + comparable);
            var primary = old.Primary.Length;
            var secondary = old.Secondary.Length;
            var tertiary = old.Tertiary.Length;
            var scalars = old.Original.Length;
            Expression<Func<Edge, string?>> codePoints = edge => edge.Fragment == null
                ? null
                : string.Concat(
                    current.Original,
                    EF
                        .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathScalars))
                        .Substring(scalars),
                    ScimUriSortParts.Terminator);

            Sort = ForEndpoint(
                Sort,
                endpointKey,
                _order == ScimTextOrder.CodePoint
                    ? codePoints
                    : edge => edge.Fragment == null
                    ? null
                    : current.Primary
                    + EF
                        .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathPrimary))
                        .Substring(primary)
                    + "0000"
                    + current.Secondary
                    + EF
                        .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathSecondary))
                        .Substring(secondary)
                    + "0000"
                    + current.Tertiary
                    + EF
                        .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathTertiary))
                        .Substring(tertiary)
                    + "0000"
                    + current.Normalized
                    + EF
                        .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathScalars))
                        .Substring(scalars)
                    + ScimUriSortParts.Terminator
                    + current.Original
                    + EF
                        .Property<string>(edge.Target, nameof(ScimResourceRecord.MembershipPathScalars))
                        .Substring(scalars));

            if (baseUri.Length == 0)
            {
                var currentBucket = ScimIdentitySearchKeys.Bucket(current.Leading(_order));
                Bucket = ForEndpoint(
                    Bucket,
                    endpointKey,
                    edge => edge.Fragment == null
                        ? long.MinValue
                        : currentBucket);
            }
        }

        public Expression<Func<Edge, ScimMembershipSearchRow>> Projection()
        {
            Expression<Func<Edge, string?, string?, string?, long, ScimMembershipSearchRow>> project =
                (edge, raw, equal, order, leading) => new ScimMembershipSearchRow
                {
                    OwnerKey = edge.OwnerKey,
                    TargetKey = edge.Target.StorageKey,
                    Position = edge.Position,
                    ValueSortBucket = edge.ValueMatch == null
                        ? long.MinValue
                        : edge.ValueBucket,
                    TypeSortBucket = edge.TypeBucket,
                    DisplaySortBucket = edge.DisplayBucket,
                    ReferenceSortBucket = leading,
                    ValueMatch = edge.ValueMatch,
                    ValueSort = edge.ValueSort,
                    DisplayMatch = edge.DisplayMatch,
                    DisplaySort = edge.DisplaySort,
                    TypeMatch = edge.TypeMatch,
                    TypeSort = edge.TypeSort,
                    ReferenceFragment = raw,
                    ReferenceMatch = equal,
                    ReferenceSort = order,
                };

            var parameter = Expression.Parameter(typeof(Edge), "edge");
            var projection = Expression.Invoke(
                project,
                parameter,
                Expression.Invoke(Fragment, parameter),
                Expression.Invoke(Match, parameter),
                Expression.Invoke(Sort, parameter),
                Expression.Invoke(Bucket, parameter));

            return Expression.Lambda<Func<Edge, ScimMembershipSearchRow>>(projection, parameter);
        }
    }
}
