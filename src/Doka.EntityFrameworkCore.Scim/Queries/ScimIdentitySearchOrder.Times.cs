namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimIdentitySearchOrder
{
    /// <summary>
    ///     Starts a page sorted by a metadata time at the time of the cursor, so the read enters the time index there.
    /// </summary>
    internal static IQueryable<ScimSearchRow> FromTime(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending,
        long time
    ) => (field, descending) switch
    {
        (ScimSearchField.Created, false) => rows.Where(row => row.Resource.CreatedUtcTicks >= time),
        (ScimSearchField.Created, true) => rows.Where(row => row.Resource.CreatedUtcTicks <= time),
        (ScimSearchField.Modified, false) => rows.Where(row => row.ModifiedUtcTicks >= time),
        (ScimSearchField.Modified, true) => rows.Where(row => row.ModifiedUtcTicks <= time),
        _ => throw ScimSearchFields.Unsupported(),
    };

    /// <summary>
    ///     Ends a page sorted by a metadata time at the time of its look-ahead row. The bound keeps every row with that
    ///     time, so the exact order of the page decides between them.
    /// </summary>
    internal static async Task<IQueryable<ScimSearchRow>> LimitTimesAsync(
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
        var keys = Keys(rows, field, []);
        if (after is not null)
        {
            keys = Following(keys, after, descending, backward, includeBoundary: false, collation);
        }

        var times = keys.Select(row => (long?)row.Bucket);
        var edge = await (descending
                ? times.OrderDescending()
                : times.Order())
            .Skip(count)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return edge is { } time
            ? FromTime(rows, field, !descending, time)
            : rows;
    }

    /// <summary>Reads the metadata times in the order of their index, so that a limit ends the read early.</summary>
    internal static IQueryable<long?> OrderTimes(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending
    )
    {
        var times = field == ScimSearchField.Created
            ? rows.Select(row => (long?)row.Resource.CreatedUtcTicks)
            : rows.Select(row => (long?)row.ModifiedUtcTicks);

        return descending
            ? times.OrderDescending()
            : times.Order();
    }
}
