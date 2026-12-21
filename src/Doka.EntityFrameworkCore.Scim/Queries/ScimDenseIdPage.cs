namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimDenseIdPage
{
    internal const int MaximumPointKeys = 4096;

    internal static async Task<IQueryable<ScimSearchRow>> SelectAsync(
        IQueryable<ScimSearchRow> rows,
        bool descending,
        int limit,
        string collation,
        CancellationToken cancellationToken
    )
    {
        if (limit <= MaximumPointKeys
            && await TrySampledPageAsync(rows, descending, limit, collation, cancellationToken)
                .ConfigureAwait(false) is { } sampled)
        {
            return sampled;
        }

        return await NarrowAsync(rows, descending, limit, collation, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Certifies a page within the common prefix of a few sampled keys, or returns null.</summary>
    private static async Task<IQueryable<ScimSearchRow>?> TrySampledPageAsync(
        IQueryable<ScimSearchRow> rows,
        bool descending,
        int limit,
        string collation,
        CancellationToken cancellationToken
    )
    {
        var sample = await rows
            .Select(row => row.Resource.IdSort)
            .Take(4)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        if (sample.Length <= 1)
        {
            return null;
        }

        var prefix = SampledPrefix(sample);
        var page = await TryPageKeysAsync(
                rows,
                descending,
                limit,
                prefix.Length,
                collation,
                prefix,
                cancellationToken)
            .ConfigureAwait(false);

        return page is null
            ? null
            : rows.Where(row => page.Contains(row.Resource.StorageKey));
    }

    /// <summary>Narrows the rows one hexadecimal digit at a time until a prefix group completes the page.</summary>
    private static async Task<IQueryable<ScimSearchRow>> NarrowAsync(
        IQueryable<ScimSearchRow> rows,
        bool descending,
        int limit,
        string collation,
        CancellationToken cancellationToken
    )
    {
        var cut = rows;
        var needed = limit;
        while (true)
        {
            var (min, offset) = await CommonPrefixAsync(cut, collation, cancellationToken)
                .ConfigureAwait(false);

            if (needed == limit
                && limit <= MaximumPointKeys)
            {
                var certified = await TryPageKeysAsync(
                        cut,
                        descending,
                        limit,
                        offset,
                        collation,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (certified is not null)
                {
                    return rows.Where(row => certified.Contains(row.Resource.StorageKey));
                }
            }

            var counts = await PrefixCountsAsync(cut, offset, descending, cancellationToken)
                .ConfigureAwait(false);

            (var selected, needed) = SelectGroup(counts, needed);
            var prefix = min[..offset] + selected.Key;
            var upper = prefix + "G";
            if (needed != selected.Count)
            {
                cut = Within(cut, prefix, upper, collation);
                continue;
            }

            var through = Through(rows, descending, selected.Key.Length == 0, prefix, upper, collation);

            return limit > MaximumPointKeys
                ? through
                : await ExactPageAsync(rows, through, limit, cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    /// <summary>Returns the smallest key of the rows and the length of the prefix all their keys share.</summary>
    private static async Task<(string Minimum, int Offset)> CommonPrefixAsync(
        IQueryable<ScimSearchRow> cut,
        string collation,
        CancellationToken cancellationToken
    )
    {
        var range = await cut
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Minimum = group.Min(row => EF.Functions.Collate(row.Resource.IdSort, collation)),
                Maximum = group.Max(row => EF.Functions.Collate(row.Resource.IdSort, collation)),
            })
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: A group exists only for rows, and every row has an ID sort key.
        var min = range.Minimum ?? throw EmptyKeys();
        var max = range.Maximum ?? throw EmptyKeys();

        return (min, min
            .AsSpan()
            .CommonPrefixLength(max.AsSpan()));
    }

    /// <summary>Counts the rows per next key digit, in page order.</summary>
    private static async Task<List<(string Key, long Count)>> PrefixCountsAsync(
        IQueryable<ScimSearchRow> cut,
        int offset,
        bool descending,
        CancellationToken cancellationToken
    )
    {
        // WHY: Fixed ASCII hex prefixes keep GROUP BY exact even at the engines' minimum filesort precision.
        var counts = await cut
            .GroupBy(row => row.Resource.IdSort.Substring(offset, 1))
            .Select(group => new
            {
                group.Key,
                Count = group.LongCount(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ordered = descending
            ? counts.OrderByDescending(g => g.Key, StringComparer.Ordinal)
            : counts.OrderBy(g => g.Key, StringComparer.Ordinal);

        return ordered
            .Select(group => (group.Key, group.Count))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();
    }

    /// <summary>Selects the first group that completes the page and returns the rows still needed from it.</summary>
    private static ((string Key, long Count) Group, int Needed) SelectGroup(
        List<(string Key, long Count)> counts,
        int needed
    )
    {
        var remaining = needed;
        var selected = counts.First(group =>
        {
            if (group.Count >= remaining)
            {
                return true;
            }

            remaining -= (int)group.Count;

            return false;
        });

        return (selected, remaining);
    }

    /// <summary>Reads the keys of an exact page and requires the prefix boundary to hold exactly the page.</summary>
    private static async Task<IQueryable<ScimSearchRow>> ExactPageAsync(
        IQueryable<ScimSearchRow> rows,
        IQueryable<ScimSearchRow> through,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var keys = await through
            .Select(row => row.Resource.StorageKey)
            .Take(limit + 1)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        if (keys.Length != limit)
        {
            throw new InvalidOperationException(
                "The selected search prefix is inconsistent with its exact page boundary.");
        }

        return rows.Where(row => keys.Contains(row.Resource.StorageKey));
    }

    /// <summary>Returns the common prefix of sampled keys, shortened by two bytes of headroom.</summary>
    private static string SampledPrefix(
        string[] sample
    )
    {
        var min = sample.Min(StringComparer.Ordinal) ?? throw EmptyKeys();
        var max = sample.Max(StringComparer.Ordinal) ?? throw EmptyKeys();
        var length = min
            .AsSpan()
            .CommonPrefixLength(max.AsSpan());

        // WHY: Leave two bytes of headroom for a difference before the sampled keys diverge.
        const int headroomHexDigits = 4;

        return min[..Math.Max(0, length - headroomHexDigits)];
    }

    /// <summary>Selects every row up to and including the group that completes the page.</summary>
    private static IQueryable<ScimSearchRow> Through(
        IQueryable<ScimSearchRow> rows,
        bool descending,
        bool emptySuffix,
        string prefix,
        string upper,
        string collation
    )
    {
        if (descending)
        {
            return rows.Where(row => EF
                    .Functions
                    .Collate(row.Resource.IdSort, collation)
                    .CompareTo(prefix)
                >= 0);
        }

        // WHY: In the empty-suffix group only the exact minimum key qualifies; it can be a prefix of a longer key.
        return emptySuffix
            ? rows.Where(row => EF
                    .Functions
                    .Collate(row.Resource.IdSort, collation)
                    .CompareTo(prefix)
                <= 0)
            : rows.Where(row => EF
                    .Functions
                    .Collate(row.Resource.IdSort, collation)
                    .CompareTo(upper)
                < 0);
    }

    private static IQueryable<ScimSearchRow> Within(
        IQueryable<ScimSearchRow> cut,
        string prefix,
        string upper,
        string collation
    ) => cut.Where(row => EF
            .Functions
            .Collate(row.Resource.IdSort, collation)
            .CompareTo(prefix)
        >= 0
        && EF
            .Functions
            .Collate(row.Resource.IdSort, collation)
            .CompareTo(upper)
        < 0);

    private static async Task<string[]?> TryPageKeysAsync(
        IQueryable<ScimSearchRow> rows,
        bool descending,
        int limit,
        int offset,
        string collation,
        string? sampledPrefix,
        CancellationToken cancellationToken
    )
    {
        const int precision = 24;

        // WHY: Each ordering component is a single hex digit, including under the minimum native filesort precision.
        var checkPrefix = !string.IsNullOrEmpty(sampledPrefix);
        var lower = sampledPrefix ?? string.Empty;
        var upper = lower + "G";
        IOrderedQueryable<ScimSearchRow> sorted;
        if (checkPrefix)
        {
            // WHY: Ordered numeric classes ensure that unseen earlier keys outside the sampled prefix reach the page
            // first.
            Expression<Func<ScimSearchRow, int>> group = row => EF
                    .Functions
                    .Collate(row.Resource.IdSort, collation)
                    .CompareTo(lower)
                < 0
                    ? -1
                    : EF
                        .Functions
                        .Collate(row.Resource.IdSort, collation)
                        .CompareTo(upper)
                    < 0
                        ? 0
                        : 1;

            sorted = descending
                ? rows.OrderByDescending(group)
                : rows.OrderBy(group);
        }
        else
        {
            sorted = descending
                ? rows.OrderByDescending(row => EF.Functions.Collate(
                    row.Resource.IdSort.Substring(offset, 1),
                    collation))
                : rows.OrderBy(row => EF.Functions.Collate(row.Resource.IdSort.Substring(offset, 1), collation));
        }

        for (var digit = checkPrefix
                ? 0
                : 1;
            digit < precision;
            digit++)
        {
            var position = offset + digit;
            sorted = descending
                ? sorted.ThenByDescending(row => EF.Functions.Collate(
                    row.Resource.IdSort.Substring(position, 1),
                    collation))
                : sorted.ThenBy(row => EF.Functions.Collate(row.Resource.IdSort.Substring(position, 1), collation));
        }

        var candidates = await sorted
            .Take(limit + 1)
            .Select(row => new
            {
                row.Resource.StorageKey,
                Suffix = row.Resource.IdSort.Substring(offset, precision),
                Inside = !checkPrefix
                    || (EF
                            .Functions
                            .Collate(row.Resource.IdSort, collation)
                            .CompareTo(lower)
                        >= 0
                        && EF
                            .Functions
                            .Collate(row.Resource.IdSort, collation)
                            .CompareTo(upper)
                        < 0),
            })
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        if (candidates.Any(row => !row.Inside)
            || (candidates.Length > limit
                && string.Equals(candidates[limit - 1].Suffix, candidates[limit].Suffix, StringComparison.Ordinal)))
        {
            return null;
        }

        return candidates
            .Take(limit)
            .Select(candidate => candidate.StorageKey)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static InvalidOperationException EmptyKeys() => new("Expected a nonempty set of ID sort keys.");
}
