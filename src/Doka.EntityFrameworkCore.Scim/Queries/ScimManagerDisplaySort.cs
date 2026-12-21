namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimManagerDisplaySort
{
    internal static IQueryable<ScimSearchRow> Join(
        DbContext context,
        IQueryable<ScimSearchRow> rows,
        ScimSearchBranch branch
    )
    {
        var visible = ScimManagerDisplayQuery.Rows(context, branch.Request);
        var key = branch.Key;

        // WHY: Scalar subqueries instead of a left join to the derived manager rows: MariaDB 12.3 drops the joined
        // row for some outer rows when the same join is repeated inside the correlated rank of a bounded filesort.
        return rows.Select(row => new ScimSearchRow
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
            UsesTypedSort = row.UsesTypedSort || row.Branch == key,
            TypedSort = row.Branch != key
                ? row.TypedSort
                : visible
                    .Where(manager => manager.OwnerKey == row.Resource.StorageKey)
                    .Select(manager => manager.DisplaySort)
                    .FirstOrDefault(),
            TypedBucket = row.Branch != key
                ? row.TypedBucket
                : visible
                    .Where(manager => manager.OwnerKey == row.Resource.StorageKey)
                    .Select(manager => (long?)manager.DisplayBucket)
                    .FirstOrDefault()
                ?? 0,
        });
    }
}
