namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimRestrictedSortPage
{
    private static Task<Candidate[]> SampleAsync(
        IQueryable<ScimSortRow> candidates,
        int offset,
        int count,
        CancellationToken cancellationToken
    ) => candidates
        .Skip(offset)
        .Take(count + 1)
        .Select(item => new Candidate(
            item.Row.Resource.StorageKey,
            new ScimSearchBoundary(item.Sort, item.Bucket, item.Missing, item.Row.Resource.IdSort)))
        .ToArrayAsync(cancellationToken);

    private static int Compare(
        ScimSearchBoundary left,
        ScimSearchBoundary right,
        bool descending
    )
    {
        var comparison = left.Missing.CompareTo(right.Missing);
        if (comparison == 0)
        {
            comparison = left.Bucket.CompareTo(right.Bucket);
        }

        if (comparison == 0)
        {
            comparison = string.CompareOrdinal(left.Sort, right.Sort);
        }

        if (comparison == 0)
        {
            return string.CompareOrdinal(left.Id, right.Id);
        }

        return descending
            ? -comparison
            : comparison;
    }

    internal static async Task<string[]?> TryOffsetKeysAsync(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending,
        int offset,
        int count,
        string collation,
        string[] missingTypes,
        CancellationToken cancellationToken
    )
    {
        var provisional = ScimIdentitySearchOrder.Apply(
            rows,
            field,
            descending,
            null,
            collation,
            false,
            missingTypes: missingTypes);

        var sample = await SampleAsync(provisional, offset, count, cancellationToken)
            .ConfigureAwait(false);

        if (sample.Length == 0)
        {
            return [];
        }

        var first = sample[0].Boundary;
        var last = first;
        foreach (var item in sample)
        {
            if (Compare(item.Boundary, first, descending) < 0)
            {
                first = item.Boundary;
            }

            if (Compare(item.Boundary, last, descending) > 0)
            {
                last = item.Boundary;
            }
        }

        // WHY: Full-key ranks prove that the provisional rows fill exactly the requested interval.
        if (await PrecedingAsync(first, cancellationToken)
                .ConfigureAwait(false)
            != offset
            || (sample.Length > 1
                && await PrecedingAsync(last, cancellationToken)
                    .ConfigureAwait(false)
                != (long)offset + sample.Length - 1))
        {
            return null;
        }

        return sample
            .Select(item => item.StorageKey)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        Task<long> PrecedingAsync(
            ScimSearchBoundary boundary,
            CancellationToken countCancellationToken
        ) => ScimIdentitySearchOrder
            .Apply(
                rows,
                field,
                descending,
                boundary,
                collation,
                false,
                backward: true,
                missingTypes: missingTypes)
            .LongCountAsync(countCancellationToken);
    }

    internal static async Task<IQueryable<ScimSearchRow>> LimitAsync(
        IQueryable<ScimSearchRow> rows,
        ScimSearchField field,
        bool descending,
        bool backward,
        ScimSearchBoundary? after,
        int count,
        string collation,
        string[] missingTypes,
        CancellationToken cancellationToken
    )
    {
        var candidates = ScimIdentitySearchOrder.Apply(
            rows,
            field,
            descending,
            after,
            collation,
            false,
            backward,
            missingTypes: missingTypes);

        var sample = await SampleAsync(candidates, 0, count, cancellationToken)
            .ConfigureAwait(false);

        if (sample.Length <= count)
        {
            var keys = sample
                .Select(item => item.StorageKey)
                .ToArray();

            return rows.Where(row => keys.Contains(row.Resource.StorageKey));
        }

        // WHY: Even a truncated filesort gives a conservative edge when the entire sampled keys are compared.
        var edge = sample[0].Boundary;
        foreach (var item in sample)
        {
            var candidate = item.Boundary;
            var comparison = Compare(candidate, edge, descending);
            if (backward
                ? comparison < 0
                : comparison > 0)
            {
                edge = candidate;
            }
        }

        var range = ScimIdentitySearchOrder.Apply(
            candidates.Select(item => item.Row),
            field,
            descending,
            edge,
            collation,
            false,
            !backward,
            missingTypes: missingTypes,
            includeBoundary: true);

        var points = await range
            .Select(item => item.Row.Resource.StorageKey)
            .Take(count + 2)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        return points.Length <= count + 1
            ? rows.Where(row => points.Contains(row.Resource.StorageKey))
            : range.Select(item => item.Row);
    }

    private sealed record Candidate(
        string StorageKey,
        ScimSearchBoundary Boundary
    );
}
