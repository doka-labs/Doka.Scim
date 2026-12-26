namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimIdentitySearchOrder
{
    internal static async Task<IQueryable<ScimSearchRow>> LimitIdBucketsAsync(
        IQueryable<ScimSearchRow> rows,
        IQueryable<ScimSearchRow> edges,
        bool descending,
        ScimSearchBoundary? after,
        int count,
        string collation,
        CancellationToken cancellationToken
    )
    {
        if (after is not null)
        {
            rows = After(rows, descending, after.Id, collation);
            edges = After(edges, descending, after.Id, collation);
        }

        // WHY: Include all ties at the page edge so arbitrarily long full keys keep their exact order.
        var ordered = (descending
                ? edges
                    .OrderByDescending(row => row.Resource.InventoryDigest)
                    .ThenByDescending(row => EF.Property<string>(row.Resource, ScimIdOrderPrefix.Name))
                : edges
                    .OrderBy(row => row.Resource.InventoryDigest)
                    .ThenBy(row => EF.Property<string>(row.Resource, ScimIdOrderPrefix.Name)))
            .Select(row => EF.Property<string>(row.Resource, ScimIdOrderPrefix.Name));

        var threshold = Math.Max(128, count + 1);
        string? edge;
        bool? dense = null;
        if (count <= ScimDenseIdPage.MaximumPointKeys)
        {
            // WHY: A filesort may truncate binary keys when the optimizer chooses a primary-key access path.
            // The extreme of count + 1 observed keys always includes at least a full page and lookahead.
            var sampleSize = count + threshold + 1;
            var sample = await ordered
                .Take(sampleSize)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);

            edge = SampledEdge(sample, descending, count);
            if (edge is not null)
            {
                var exceeds = sample.Count(key => string.Equals(key, edge, StringComparison.Ordinal)) > threshold;
                if (exceeds || sample.Length < sampleSize)
                {
                    dense = exceeds;
                }
            }
        }
        else
        {
            edge = await ordered
                .Skip(count)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        if (edge is null)
        {
            if (after is null
                || count > ScimDenseIdPage.MaximumPointKeys)
            {
                return rows;
            }

            var tail = await rows
                .Select(row => row.Resource.StorageKey)
                .Take(count + 1)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);

            return rows.Where(row => tail.Contains(row.Resource.StorageKey));
        }

        var bounded = Bounded(rows, descending, edge);
        if (dense is null)
        {
            var same = bounded.Where(row => EF.Property<string>(row.Resource, ScimIdOrderPrefix.Name) == edge);
            dense = count <= ScimDenseIdPage.MaximumPointKeys
                ? (await same
                    .Select(_ => 1)
                    .Take(threshold + 1)
                    .ToArrayAsync(cancellationToken)
                    .ConfigureAwait(false)).Length
                > threshold
                : await same
                    .Skip(threshold)
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false);
        }

        return dense.Value
            ? await ScimDenseIdPage
                .SelectAsync(bounded, descending, count + 1, collation, cancellationToken)
                .ConfigureAwait(false)
            : bounded;
    }

    private static IQueryable<ScimSearchRow> After(
        IQueryable<ScimSearchRow> rows,
        bool descending,
        string id,
        string collation
    )
    {
        var floor = ScimIdOrderPrefix.Of(id);

        return descending
            ? rows.Where(row => EF
                    .Property<string>(row.Resource, ScimIdOrderPrefix.Name)
                    .CompareTo(floor)
                <= 0
                && (EF
                        .Property<string>(row.Resource, ScimIdOrderPrefix.Name)
                        .CompareTo(floor)
                    < 0
                    || EF
                        .Functions
                        .Collate(row.Resource.IdSort, collation)
                        .CompareTo(id)
                    < 0))
            : rows.Where(row => EF
                    .Property<string>(row.Resource, ScimIdOrderPrefix.Name)
                    .CompareTo(floor)
                >= 0
                && (EF
                        .Property<string>(row.Resource, ScimIdOrderPrefix.Name)
                        .CompareTo(floor)
                    > 0
                    || EF
                        .Functions
                        .Collate(row.Resource.IdSort, collation)
                        .CompareTo(id)
                    > 0));
    }

    /// <summary>
    ///     Returns the extreme order prefix of a full page plus look-ahead, or null when the sample ends first.
    /// </summary>
    private static string? SampledEdge(
        string[] sample,
        bool descending,
        int count
    )
    {
        if (sample.Length <= count)
        {
            return null;
        }

        var page = sample.Take(count + 1);

        return descending
            ? page.Min(StringComparer.Ordinal)
            : page.Max(StringComparer.Ordinal);
    }

    private static IQueryable<ScimSearchRow> Bounded(
        IQueryable<ScimSearchRow> rows,
        bool descending,
        string edge
    ) => descending
        ? rows.Where(row => EF
                .Property<string>(row.Resource, ScimIdOrderPrefix.Name)
                .CompareTo(edge)
            >= 0)
        : rows.Where(row => EF
                .Property<string>(row.Resource, ScimIdOrderPrefix.Name)
                .CompareTo(edge)
            <= 0);
}
