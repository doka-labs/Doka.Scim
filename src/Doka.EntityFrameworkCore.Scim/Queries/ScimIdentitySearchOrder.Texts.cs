namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimIdentitySearchOrder
{
    /// <summary>
    ///     Limits a page sorted by an optional text column to the values between the cursor and the look-ahead row, so
    ///     the read uses the index of the column. The bounds keep every row with an edge bucket, so the exact order of
    ///     the page decides between them.
    /// </summary>
    /// <remarks>
    ///     Resources without a value follow all values in ascending order and precede them in descending order. A page
    ///     that spans both groups stays unlimited.
    /// </remarks>
    internal static async Task<IQueryable<ScimSearchRow>> LimitTextsAsync(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending,
        bool backward,
        ScimSearchBoundary? after,
        int count,
        string collation,
        CancellationToken cancellationToken
    )
    {
        if (after is { Missing: true })
        {
            return descending
                ? rows
                : WithoutText(rows, field);
        }

        if (descending
            && after is null
            && await WithoutText(rows, field)
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            return rows;
        }

        var present = FromText(rows, field, descending, after?.Bucket);
        var following = after is null
            ? present
            : Following(Keys(present, field, []), after, descending, backward, includeBoundary: false, collation)
                .Select(item => item.Row);

        var buckets = field == ScimSearchField.ExternalId
            ? following.Select(row => (long?)row.Resource.ExternalBucket)
            : following.Select(row => (long?)row.Resource.DisplayBucket);

        var edge = await (descending
                ? buckets.OrderDescending()
                : buckets.Order())
            .Skip(count)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (edge is { } bucket)
        {
            return FromText(present, field, !descending, bucket);
        }

        return descending
            ? present
            : rows;
    }

    /// <summary>Keeps the rows that have a value of the text column, from a bucket on if one is given.</summary>
    internal static IQueryable<ScimSearchRow> FromText(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending,
        long? bucket
    )
    {
        var present = field == ScimSearchField.ExternalId
            ? rows.Where(row => row.Resource.ExternalSort != null)
            : rows.Where(row => row.Resource.DisplaySort != null);

        if (bucket is not { } edge)
        {
            return present;
        }

        return (field, descending) switch
        {
            (ScimSearchField.ExternalId, false) => present.Where(row => row.Resource.ExternalBucket >= edge),
            (ScimSearchField.ExternalId, true) => present.Where(row => row.Resource.ExternalBucket <= edge),
            (ScimSearchField.DisplayName, false) => present.Where(row => row.Resource.DisplayBucket >= edge),
            (ScimSearchField.DisplayName, true) => present.Where(row => row.Resource.DisplayBucket <= edge),
            _ => throw ScimSearchFields.Unsupported(),
        };
    }

    // WHY: The bucket of a missing value leads the read to these rows in the index.
    private static IQueryable<ScimSearchRow> WithoutText(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field
    ) => field == ScimSearchField.ExternalId
        ? rows.Where(row => row.Resource.ExternalBucket == ScimIdentitySearchKeys.EmptyBucket
            && row.Resource.ExternalSort == null)
        : rows.Where(row => row.Resource.DisplayBucket == ScimIdentitySearchKeys.EmptyBucket
            && row.Resource.DisplaySort == null);
}
