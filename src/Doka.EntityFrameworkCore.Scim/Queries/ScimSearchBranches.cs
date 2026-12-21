namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSearchBranches
{
    internal static List<ScimSearchBranch> Expand(
        IReadOnlyList<ScimIdentitySearchRequest> requests
    )
    {
        List<ScimSearchBranch> branches = [];

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            branches.Add(new ScimSearchBranch(TypeKey(request), request, null));
            if (request.FieldVariants is not { Count: > 0 } variants)
            {
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variant in variants)
            {
                if (variant.Ids.Any(id => !seen.Add(id)))
                {
                    throw new ArgumentException("Overlapping search field profiles.", nameof(requests));
                }

                var key = "field-profile/" + branches.Count.ToString(CultureInfo.InvariantCulture);

                var narrowed = request with
                {
                    CanReadSchema =
                    schema
                        => (request.CanReadSchema?.Invoke(schema) ?? schema == request.ResourceType.BaseSchema.Id)
                        && variant.CanReadSchema(schema),
                    CanReadField =
                    (schema, path) => request.CanReadField(schema, path) && variant.CanReadField(schema, path),
                    VersionVariant = variant.VersionVariant,
                };

                branches.Add(new ScimSearchBranch(key, narrowed, variant));
            }
        }

        return branches;
    }

    internal static IQueryable<ScimSearchRow> Assign(
        IQueryable<ScimSearchRow> rows,
        List<ScimSearchBranch> branches,
        string collation
    )
    {
        var row = Expression.Parameter(typeof(ScimSearchRow), "row");
        Expression key = Expression.Property(row, nameof(ScimSearchRow.Branch));
        var changed = false;

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < branches.Count; index++)
        {
            var branch = branches[index];
            if (branch.Variant is not { } variant)
            {
                continue;
            }

            var kind = TypeKey(branch.Request);
            var ids = variant
                .Ids
                .Select(ScimIdentitySearchKeys.Match)
                .ToArray();

            Expression<Func<ScimSearchRow, bool>> member = item
                => item.Resource.ScopeTypeKey == kind
                && ids.Contains(EF.Functions.Collate(item.Resource.IdMatch, collation));

            key = Expression.Condition(Expression.Invoke(member, row), Expression.Constant(branch.Key), key);
            changed = true;
        }

        if (!changed)
        {
            return rows;
        }

        var members = typeof(ScimSearchRow)
            .GetProperties()
            .Select(property => Expression.Bind(
                property,
                property.Name == nameof(ScimSearchRow.Branch)
                    ? key
                    : Expression.Property(row, property)));

        var select = Expression.MemberInit(Expression.New(typeof(ScimSearchRow)), members);

        return rows.Select(Expression.Lambda<Func<ScimSearchRow, ScimSearchRow>>(select, row));
    }

    private static string TypeKey(
        ScimIdentitySearchRequest request
    ) => ScimIdentityReservation.KeyFor(request.Scope.TenantId, request.Scope.SourceId, request.ResourceType.Name);
}
