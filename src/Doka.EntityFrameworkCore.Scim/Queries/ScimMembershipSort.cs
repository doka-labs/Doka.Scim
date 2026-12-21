namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimMembershipSort
{
    internal static string Resolve(
        ScimIdentitySearchRequest request,
        ScimFilterPath path
    )
    {
        var resource = request.ResourceType;
        var schema = resource.BaseSchema.Id;
        if (path.SubAttribute is null
            || !resource.TryResolveAttribute(schema, path.Attribute, null, out var parent)
            || !resource.TryResolveAttribute(schema, path.Attribute, path.SubAttribute, out var leaf))
        {
            throw ScimSearchFields.Unsupported();
        }

        if (!request.CanReadField(schema, parent.Name)
            || !request.CanReadField(schema, parent.Name + "." + leaf.Name))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The sort is outside the authorized field scope.");
        }

        return leaf.Name;
    }

    internal static IQueryable<ScimSearchRow> Join(
        DbContext context,
        IQueryable<ScimSearchRow> rows,
        ScimIdentitySearchRequest request,
        string child,
        string collation,
        string branch
    )
    {
        var edges = ScimMembershipSearchQuery.Create(context, request);
        var selected = edges.Where(edge => !edges.Any(other => other.OwnerKey == edge.OwnerKey
            && (other.Position < edge.Position
                || (other.Position == edge.Position
                    && EF
                        .Functions
                        .Collate(other.TargetKey, collation)
                        .CompareTo(EF.Functions.Collate(edge.TargetKey, collation))
                    < 0))));

        return from row in rows
            join edge in selected on row.Resource.StorageKey equals edge.OwnerKey into matches
            from edge in matches.DefaultIfEmpty()
            select new ScimSearchRow
            {
                Branch = row.Branch,
                Resource = row.Resource,
                Revision = row.Revision,
                ModifiedUtcTicks = row.ModifiedUtcTicks,
                VersionToken = row.VersionToken,
                UserName = row.UserName,
                Active = row.Active,
                UserNameMatch = row.UserNameMatch,
                UserNameSort = row.UserNameSort,
                UserNameBucket = row.UserNameBucket,
                UsesTypedSort = row.UsesTypedSort || row.Branch == branch,
                TypedSort = row.Branch != branch
                    ? row.TypedSort

                    // WHY: The left join projects NULL for a missing edge row in SQL although the mapped key
                    // is non-nullable.
                    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                    : edge.OwnerKey == null
                        ? null
                        : child == ScimAttributeNames.Value
                            ? edge.ValueSort
                            : child == ScimAttributeNames.Display
                                ? edge.DisplaySort
                                : child == ScimAttributeNames.Type
                                    ? edge.TypeSort
                                    : edge.ReferenceSort,
                TypedBucket = row.Branch != branch
                    ? row.TypedBucket
                    : edge.OwnerKey == null
                        ? 0
                        : child == ScimAttributeNames.Value
                            ? edge.ValueSortBucket
                            : child == ScimAttributeNames.Display
                                ? edge.DisplaySortBucket
                                : child == ScimAttributeNames.Type
                                    ? edge.TypeSortBucket
                                    : edge.ReferenceSortBucket,
            };
    }
}
