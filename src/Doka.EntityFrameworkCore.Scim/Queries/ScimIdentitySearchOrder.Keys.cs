namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimIdentitySearchOrder
{
    /// <summary>
    ///     Starts a page sorted by the id or a metadata time at the key of the cursor, so the read enters the index of
    ///     the sort key there. The bound keeps every row with that key, so the exact order of the page decides between
    ///     them.
    /// </summary>
    internal static IQueryable<ScimSearchRow> FromKey(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending,
        long key
    ) => (field, descending) switch
    {
        (ScimSearchField.Id, false) => rows.Where(row => row.Resource.IdBucket >= key),
        (ScimSearchField.Id, true) => rows.Where(row => row.Resource.IdBucket <= key),
        (ScimSearchField.Created, false) => rows.Where(row => row.Resource.CreatedUtcTicks >= key),
        (ScimSearchField.Created, true) => rows.Where(row => row.Resource.CreatedUtcTicks <= key),
        (ScimSearchField.Modified, false) => rows.Where(row => row.ModifiedUtcTicks >= key),
        (ScimSearchField.Modified, true) => rows.Where(row => row.ModifiedUtcTicks <= key),
        _ => throw ScimSearchFields.Unsupported(),
    };

    /// <summary>
    ///     Reads the sort key of the look-ahead row of a page, or null when the page is the last one.
    /// </summary>
    internal static Task<long?> ReadEdgeAsync(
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
        if (after is not null)
        {
            rows = Following(Keys(rows, field, []), after, descending, backward, includeBoundary: false, collation)
                .Select(item => item.Row);
        }

        return OrderKeys(rows, field, descending)
            .Skip(count)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Reads the sort keys in the order of their index, so that a limit ends the read early.</summary>
    /// <remarks>
    ///     WHY: The index starts with the digest of the inventory. Naming it keeps the order of the index for a read
    ///     that selects the inventory by a range.
    /// </remarks>
    internal static IQueryable<long?> OrderKeys(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending
    )
    {
        var keys = field switch
        {
            ScimSearchField.Id => rows.Select(row => new IndexKey
            {
                Digest = row.Resource.InventoryDigest,
                Bucket = row.Resource.IdBucket,
            }),
            ScimSearchField.Created => rows.Select(row => new IndexKey
            {
                Digest = row.Resource.InventoryDigest,
                Bucket = row.Resource.CreatedUtcTicks,
            }),
            ScimSearchField.Modified => rows.Select(row => new IndexKey
            {
                Digest = row.Resource.InventoryDigest,
                Bucket = row.ModifiedUtcTicks,
            }),
            ScimSearchField.ExternalId => rows.Select(row => new IndexKey
            {
                Digest = row.Resource.InventoryDigest,
                Bucket = row.Resource.ExternalBucket,
            }),
            ScimSearchField.DisplayName => rows.Select(row => new IndexKey
            {
                Digest = row.Resource.InventoryDigest,
                Bucket = row.Resource.DisplayBucket,
            }),
            _ => throw ScimSearchFields.Unsupported(),
        };

        var ordered = descending
            ? keys
                .OrderByDescending(key => key.Digest)
                .ThenByDescending(key => key.Bucket)
            : keys
                .OrderBy(key => key.Digest)
                .ThenBy(key => key.Bucket);

        return ordered.Select(key => (long?)key.Bucket);
    }

    /// <summary>The columns of an index of the resources that orders the pages of an inventory.</summary>
    private sealed class IndexKey
    {
        public required string Digest { get; init; }
        public required long Bucket { get; init; }
    }
}
