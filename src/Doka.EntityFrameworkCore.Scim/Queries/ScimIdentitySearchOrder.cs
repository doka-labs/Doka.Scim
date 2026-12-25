namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimIdentitySearchOrder
{
    internal static IQueryable<ScimSortRow> Apply(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending,
        ScimSearchBoundary? after,
        string collation,
        bool boundedFilesort,
        bool backward = false,
        long largeOffset = 0,
        string[]? missingTypes = null,
        bool includeBoundary = false
    )
    {
        missingTypes ??= [];
        var hasMissingTypes = missingTypes.Length > 0;
        var all = Keys(rows, field, missingTypes);
        var remaining = all;
        var reversePrimary = descending != backward;
        if (largeOffset > 0)
        {
            remaining = SkipLarge(remaining, all, descending, largeOffset, collation);
        }

        if (after is { } cursor)
        {
            remaining = Following(remaining, cursor, reversePrimary, backward, includeBoundary, collation);
        }

        var order = reversePrimary
            ? remaining
                .OrderByDescending(row => row.Missing)
                .ThenByDescending(row => row.Bucket)
            : remaining
                .OrderBy(row => row.Missing)
                .ThenBy(row => row.Bucket);

        if (boundedFilesort)
        {
            return RankCollisions(
                order,
                all,
                field,
                reversePrimary,
                backward,
                hasMissingTypes,
                collation);
        }

        // WHY: The text key of a field that orders by its bucket alone is NULL; SQL Server rejects a collation on it.
        if (!OrdersByBucketAlone(field))
        {
            order = reversePrimary
                ? order.ThenByDescending(row => EF.Functions.Collate(row.Sort, collation))
                : order.ThenBy(row => EF.Functions.Collate(row.Sort, collation));
        }

        return backward
            ? order
                .ThenByDescending(row => row.Row.Resource.IdBucket)
                .ThenByDescending(row => EF.Functions.Collate(row.Row.Resource.IdSort, collation))
            : order
                .ThenBy(row => row.Row.Resource.IdBucket)
                .ThenBy(row => EF.Functions.Collate(row.Row.Resource.IdSort, collation));
    }

    /// <summary>Reports whether the field orders by its numeric bucket alone and has no text key.</summary>
    private static bool OrdersByBucketAlone(
        ScimSearchField field
    ) => field is ScimSearchField.Active or ScimSearchField.Created or ScimSearchField.Modified;

    /// <summary>Projects the sort key, the numeric bucket and the missing flag of the selected field.</summary>
    private static IQueryable<ScimSortRow> Keys(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        string[] missingTypes
    )
    {
        var hasMissingTypes = missingTypes.Length > 0;
        var all = rows
            .Select(row => new ScimSortRow
            {
                Row = row,
                Sort = hasMissingTypes && missingTypes.Contains(row.Branch)
                    ? null
                    : row.UsesTypedSort
                        ? field == ScimSearchField.Active
                            ? null
                            : row.TypedSort
                        : field == ScimSearchField.Id
                            ? row.Resource.IdSort
                            : field == ScimSearchField.ExternalId
                                ? row.Resource.ExternalSort
                                : field == ScimSearchField.DisplayName
                                    ? row.Resource.DisplaySort
                                    : field == ScimSearchField.UserName
                                        ? row.UserNameSort
                                        : null,
                Bucket = hasMissingTypes && missingTypes.Contains(row.Branch)
                    ? 0
                    : row.UsesTypedSort
                        ? row.TypedBucket
                        : field == ScimSearchField.Id
                            ? row.Resource.IdBucket
                            : field == ScimSearchField.ExternalId
                                ? row.Resource.ExternalBucket
                                : field == ScimSearchField.DisplayName
                                    ? row.Resource.DisplayBucket
                                    : field == ScimSearchField.UserName
                                        ? row.UserNameBucket ?? 0
                                        : field == ScimSearchField.Active
                                            ? row.Active == true
                                                ? 1
                                                : 0
                                            : field == ScimSearchField.Created
                                                ? row.Resource.CreatedUtcTicks
                                                : row.ModifiedUtcTicks,
                Missing = (hasMissingTypes && missingTypes.Contains(row.Branch))
                    || (row.UsesTypedSort
                        ? row.TypedSort == null
                        : field == ScimSearchField.ExternalId
                            ? row.Resource.ExternalSort == null
                            : field == ScimSearchField.DisplayName
                                ? row.Resource.DisplaySort == null
                                : field == ScimSearchField.UserName
                                    ? row.UserNameSort == null
                                    : field == ScimSearchField.Active && !row.Active.HasValue),
            })
            .Select(item => new ScimSortRow
            {
                Row = item.Row,
                Missing = item.Missing,
                Sort = item.Missing
                    ? null
                    : item.Sort,
                Bucket = item.Missing
                    ? 0
                    : item.Bucket,
            });

        if (OrdersByBucketAlone(field))
        {
            // WHY: These fields order by their bucket alone. A text key that is NULL in every branch is typed as
            // binary by MySQL 8.4, which then rejects the collation on it; a plain NULL lets the comparison fold away.
            all = all.Select(item => new ScimSortRow
            {
                Row = item.Row,
                Missing = item.Missing,
                Sort = null,
                Bucket = item.Bucket,
            });
        }

        return all;
    }

    /// <summary>
    /// Skips an in-range offset larger than Int32 by counting the preceding rows in the same complete order, because
    /// LINQ Skip accepts only Int32.
    /// </summary>
    private static IQueryable<ScimSortRow> SkipLarge(
        IQueryable<ScimSortRow> remaining,
        IQueryable<ScimSortRow> all,
        bool descending,
        long largeOffset,
        string collation
    )
    {
        return remaining.Where(item => all.LongCount(other => other.Missing != item.Missing
                ? descending
                    ? other.Missing
                    : !other.Missing
                : !item.Missing && other.Bucket != item.Bucket
                    ? descending
                        ? other.Bucket > item.Bucket
                        : other.Bucket < item.Bucket
                    : !item.Missing
                    && item.Sort != null
                    && EF.Functions.Collate(other.Sort, collation) != EF.Functions.Collate(item.Sort, collation)
                        ? descending
                            ? other.Sort != null
                            && EF
                                .Functions
                                .Collate(other.Sort, collation)
                                .CompareTo(EF.Functions.Collate(item.Sort, collation))
                            > 0
                            : other.Sort != null
                            && EF
                                .Functions
                                .Collate(other.Sort, collation)
                                .CompareTo(EF.Functions.Collate(item.Sort, collation))
                            < 0
                        : EF
                            .Functions
                            .Collate(other.Row.Resource.IdSort, collation)
                            .CompareTo(EF.Functions.Collate(item.Row.Resource.IdSort, collation))
                        < 0)
            >= largeOffset);
    }

    /// <summary>Keeps the rows after the cursor position in the requested direction.</summary>
    private static IQueryable<ScimSortRow> Following(
        IQueryable<ScimSortRow> remaining,
        ScimSearchBoundary cursor,
        bool reversePrimary,
        bool backward,
        bool includeBoundary,
        string collation
    )
    {
        var sortKey = cursor.Sort;
        var id = cursor.Id;
        var bucket = cursor.Bucket;
        var missing = cursor.Missing;

        return remaining.Where(item => (includeBoundary && item.Row.Resource.IdSort == id)
            || (item.Missing != missing
                ? reversePrimary
                    ? !item.Missing
                    : item.Missing
                : item.Missing
                    ? backward
                        ? EF
                            .Functions
                            .Collate(item.Row.Resource.IdSort, collation)
                            .CompareTo(id)
                        < 0
                        : EF
                            .Functions
                            .Collate(item.Row.Resource.IdSort, collation)
                            .CompareTo(id)
                        > 0
                    : item.Bucket != bucket
                        ? reversePrimary
                            ? item.Bucket < bucket
                            : item.Bucket > bucket
                        : item.Sort != null && EF.Functions.Collate(item.Sort, collation) != sortKey
                            ? reversePrimary
                                ? EF
                                    .Functions
                                    .Collate(item.Sort, collation)
                                    .CompareTo(sortKey)
                                < 0
                                : EF
                                    .Functions
                                    .Collate(item.Sort, collation)
                                    .CompareTo(sortKey)
                                > 0
                            : backward
                                ? EF
                                    .Functions
                                    .Collate(item.Row.Resource.IdSort, collation)
                                    .CompareTo(id)
                                < 0
                                : EF
                                    .Functions
                                    .Collate(item.Row.Resource.IdSort, collation)
                                    .CompareTo(id)
                                > 0));
    }

    private static IOrderedQueryable<ScimSortRow> RankCollisions(
        IOrderedQueryable<ScimSortRow> order,
        IQueryable<ScimSortRow> all,
        ScimSearchField field,
        bool reversePrimary,
        bool backward,
        bool hasMissingTypes,
        string collation
    )
    {
        // WHY: MariaDB/MySQL filesort can truncate long text keys. Rank full-key collisions inside an indexed numeric
        // bucket.
        if (!OrdersByBucketAlone(field))
        {
            // WHY: The bucket of a sort row is a CASE expression, which no index serves, so every row would be compared
            // with all others. A stored bucket column lets each row read only its own bucket.
            var stored = all.Select(other => new
            {
                other.Sort,
                Bucket = other.Row.UsesTypedSort
                    ? other.Row.TypedBucket
                    : field == ScimSearchField.ExternalId
                        ? other.Row.Resource.ExternalBucket
                        : field == ScimSearchField.DisplayName
                            ? other.Row.Resource.DisplayBucket
                            : field == ScimSearchField.UserName
                                ? other.Row.UserNameBucket
                                : other.Row.Resource.IdBucket,
            });

            order = reversePrimary
                ? order.ThenByDescending(row => stored.LongCount(other => other.Bucket == row.Bucket
                    && other.Sort != null
                    && EF
                        .Functions
                        .Collate(other.Sort, collation)
                        .CompareTo(EF.Functions.Collate(row.Sort, collation))
                    < 0))
                : order.ThenBy(row => stored.LongCount(other => other.Bucket == row.Bucket
                    && other.Sort != null
                    && EF
                        .Functions
                        .Collate(other.Sort, collation)
                        .CompareTo(EF.Functions.Collate(row.Sort, collation))
                    < 0));
        }

        if (field == ScimSearchField.Id
            && !hasMissingTypes)
        {
            return order;
        }

        return backward
            ? order
                .ThenByDescending(row => row.Row.Resource.IdBucket)
                .ThenByDescending(row => all.LongCount(other => other.Row.Resource.IdBucket == row.Row.Resource.IdBucket
                    && EF
                        .Functions
                        .Collate(other.Row.Resource.IdSort, collation)
                        .CompareTo(EF.Functions.Collate(row.Row.Resource.IdSort, collation))
                    < 0))
            : order
                .ThenBy(row => row.Row.Resource.IdBucket)
                .ThenBy(row => all.LongCount(other => other.Row.Resource.IdBucket == row.Row.Resource.IdBucket
                    && EF
                        .Functions
                        .Collate(other.Row.Resource.IdSort, collation)
                        .CompareTo(EF.Functions.Collate(row.Row.Resource.IdSort, collation))
                    < 0));
    }
}
