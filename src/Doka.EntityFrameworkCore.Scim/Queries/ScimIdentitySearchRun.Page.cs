namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimIdentitySearchRun
{
    /// <summary>Prepares the referenced search keys, enforces the result limits and reads one page.</summary>
    public async Task<ScimIdentityPage> ReadPageAsync(
        ScimSearchRows query,
        CancellationToken cancellationToken
    )
    {
        await PrepareKeysAsync(query, cancellationToken)
            .ConfigureAwait(false);

        var offset = _request.StartIndex - 1;
        var count = await CountAsync(query.Matches, offset, cancellationToken)
            .ConfigureAwait(false);

        if (count.Empty)
        {
            return new ScimIdentityPage([], 0, null, Snapshots: [], Positions: []);
        }

        var total = _request.IncludeTotal
            ? count.Observed ?? count.Evidence?.Value
            : null;

        if (_request.Count == 0
            || offset >= count.Observed)
        {
            return new ScimIdentityPage([], total, null, Snapshots: [], Positions: [], CountEvidence: count.Evidence);
        }

        var (pageRows, pageOffset) = await LimitPageRowsAsync(query, offset, count.Observed, cancellationToken)
            .ConfigureAwait(false);

        var result = await Project(Sort(pageRows, offset), pageOffset)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var more = TrimPage(result);
        var (next, previous) = await NavigateAsync(query.Edges, result, offset, count.Observed, more, cancellationToken)
            .ConfigureAwait(false);

        var page = StoredResources(result);
        var snapshots = await SnapshotsAsync(query.Resources, result, page, cancellationToken)
            .ConfigureAwait(false);

        return new ScimIdentityPage(
            page,
            total,
            next,
            previous,
            snapshots,
            Positions(result),
            count.Evidence);
    }

    /// <summary>
    /// Prepares the binding, reference, membership, manager and version keys the branch queries read.
    /// </summary>
    private async Task PrepareKeysAsync(
        ScimSearchRows query,
        CancellationToken cancellationToken
    )
    {
        await ScimTextOrderRecord
            .RequireForSearchAsync(_context, cancellationToken)
            .ConfigureAwait(false);

        await ScimEntraBindingState
            .RequireRequestedAsync(_context, _request.Scope, cancellationToken)
            .ConfigureAwait(false);

        if (_request.Scope.ServiceBase is not null)
        {
            await ScimReferenceSource
                .EnsureAsync(_context, _request.Scope, null, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _requests.Count; index++)
        {
            var branch = _requests[index];
            await ScimReferenceSource
                .EnsureTypeAsync(_context, branch.Scope, branch.ResourceType, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var branch in query.WireBranches)
        {
            ScimVersionValueQuery.EnsureReady(branch);
        }

        foreach (var candidates in _versionQueries.Where(item => item.HasCandidates))
        {
            await candidates
                .PrepareAsync(_context, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Enforces the matching limit and reads the total or the count evidence the request asks for; an empty result
    /// under a count estimator ends the search early.
    /// </summary>
    private async Task<SearchCount> CountAsync(
        IQueryable<ScimSearchRow> matches,
        long offset,
        CancellationToken cancellationToken
    )
    {
        var limit = RequireLimit(_requests);
        if (limit is { } bound
            && (!_request.IncludeTotal || _request.Estimator is not null))
        {
            var exceeds = bound <= int.MaxValue
                ? await matches
                    .OrderBy(item => item.Resource.StorageKey)
                    .Skip((int)bound)
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false)
                : await matches
                    .LongCountAsync(cancellationToken)
                    .ConfigureAwait(false)
                > bound;

            if (exceeds)
            {
                throw TooMany();
            }
        }

        long? observedCount = null;
        ScimSearchTotal? evidence = null;
        if (_request is { IncludeTotal: true, Estimator: { } estimator })
        {
            RequireQualifiedEstimator(offset, estimator);
            if (!await matches
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                return new SearchCount(null, null, true);
            }

            evidence = await estimator
                .EstimateAsync(CompleteRequests(), cancellationToken)
                .ConfigureAwait(false);

            RequireEvidence(evidence);
        }
        else if (_request.IncludeTotal
            || offset > int.MaxValue)
        {
            observedCount = await matches
                .LongCountAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        if (observedCount > limit)
        {
            throw TooMany();
        }

        return new SearchCount(observedCount, evidence, false);
    }

    /// <summary>Narrows the sorted rows to a bounded candidate set where that is exact.</summary>
    private async Task<(IQueryable<ScimSearchRow> Rows, long Offset)> LimitPageRowsAsync(
        ScimSearchRows query,
        long offset,
        long? observedCount,
        CancellationToken cancellationToken
    )
    {
        var rows = query.Sorted;
        var pageRows = rows;
        var pageOffset = offset;
        if (UsesRestrictedSortPage(offset, observedCount))
        {
            if (offset == 0)
            {
                pageRows = await ScimRestrictedSortPage
                    .LimitAsync(
                        rows,
                        _order,
                        _request.Descending,
                        _request.Backward,
                        _after,
                        _request.Count,
                        _collation,
                        [.. _absentSort],
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (await ScimRestrictedSortPage
                    .TryOffsetKeysAsync(
                        rows,
                        _order,
                        _request.Descending,
                        (int)offset,
                        _request.Count,
                        _collation,
                        [.. _absentSort],
                        cancellationToken)
                    .ConfigureAwait(false) is { } keys)
            {
                pageRows = rows.Where(row => keys.Contains(row.Resource.StorageKey));
                pageOffset = 0;
            }
        }

        if (UsesIdBuckets(offset))
        {
            pageRows = await ScimIdentitySearchOrder
                .LimitIdBucketsAsync(
                    rows,
                    query.Edges,
                    _request.Descending != _request.Backward,
                    _after,
                    _request.Count,
                    _collation,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else if (offset == 0
            && UsesKeyIndex())
        {
            pageRows = await LimitKeysAsync(rows, query.Edges, cancellationToken)
                .ConfigureAwait(false);
        }

        if (UsesTextIndex(offset))
        {
            pageRows = await ScimIdentitySearchOrder
                .LimitTextsAsync(
                    rows,
                    query.Edges,
                    _order,
                    _request.Descending != _request.Backward,
                    _request.Backward,
                    _after,
                    _request.Count,
                    _collation,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return (pageRows, pageOffset);
    }

    /// <summary>
    ///     Returns the continuation positions after and before the page, probing for earlier rows if needed.
    /// </summary>
    private async Task<(ScimSearchPosition? Next, ScimSearchPosition? Previous)> NavigateAsync(
        IQueryable<ScimSearchRow> rows,
        List<ScimSearchPageRow> result,
        long offset,
        long? observedCount,
        bool more,
        CancellationToken cancellationToken
    )
    {
        if (result.Count == 0)
        {
            return (null, null);
        }

        var opposite = offset > 0;
        if (_after is not null)
        {
            if (observedCount.HasValue
                && !more)
            {
                opposite = observedCount.Value > result.Count;
            }
            else if (!observedCount.HasValue
                || observedCount.Value > (long)result.Count + 1)
            {
                opposite = await HasOppositeRowsAsync(rows, result, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return Navigation(result, more, opposite);
    }

    /// <summary>Reads the snapshots of the page per branch and returns them in page order.</summary>
    private async Task<ScimResourceSnapshot[]> SnapshotsAsync(
        IQueryable<ScimResourceRecord> resources,
        List<ScimSearchPageRow> result,
        ScimStoredResource[] page,
        CancellationToken cancellationToken
    )
    {
        var snapshotsById = new Dictionary<string, ScimResourceSnapshot>(StringComparer.Ordinal);
        var fieldBranches = result.ToDictionary(row => row.Id, row => row.Branch, StringComparer.Ordinal);
        foreach (var group in page.GroupBy(row => fieldBranches[row.Id]))
        {
            var current = group.ToArray();
            var snapshots = await ScimSearchSnapshots
                .ReadAsync(_context, _byBranch[group.Key], resources, current, _devices, cancellationToken)
                .ConfigureAwait(false);

            for (var index = 0; index < current.Length; index++)
            {
                snapshotsById.Add(current[index].Id, snapshots[index]);
            }
        }

        return page
            .Select(row => snapshotsById[row.Id])

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static ScimProtocolException TooMany() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.TooMany,
        "The search exceeds the permitted result set. Supply a narrower filter.");

    private static long? RequireLimit(
        IReadOnlyList<ScimIdentitySearchRequest> requests
    )
    {
        var limit = requests[0].MaximumMatchingResources;
        if (limit is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requests));
        }

        return limit;
    }

    private static void RequireQualifiedEstimator(
        long offset,
        IScimSearchTotalEstimator estimator
    )
    {
        if (offset != 0
            || string.IsNullOrWhiteSpace(estimator.ContractId))
        {
            throw new InvalidOperationException("The selected count estimator is not qualified for this search.");
        }
    }

    private ScimIdentitySearchRequest[] CompleteRequests() => _requests
        .Select(item => item with
        {
            StartIndex = 1,
            Count = 0,
            After = null,
            Backward = false,
            Estimator = null,
        })

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static void RequireEvidence(
        ScimSearchTotal? evidence
    )
    {
        if (evidence is null
            || evidence.Value == 0)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The count evidence conflicts with the authorized query.");
        }
    }

    private bool UsesRestrictedSortPage(
        long offset,
        long? observedCount
    ) => _provider == "Doka.EntityFrameworkCore.MySql"
        && _restrictedSorts.Count > 0
        && offset <= int.MaxValue
        && _request.Count <= ScimDenseIdPage.MaximumPointKeys
        && (observedCount is null || observedCount > _request.Count + 1);

    /// <summary>Reports whether every branch sorts by the same stored column of the resource.</summary>
    private bool HasPlainSort() => _absentSort.Count == 0
        && _typedTypes.Count == 0
        && _metadata.Count == 0
        && _constants.Count == 0
        && _membershipSort.Count == 0;

    private bool UsesIdBuckets(
        long offset
    ) => _provider == "Doka.EntityFrameworkCore.MySql"
        && _order == ScimSearchField.Id
        && HasPlainSort()
        && _request.Filter is null
        && offset == 0
        && _request.Count < int.MaxValue
        && (_after is null || _after.Sort == _after.Id);

    /// <summary>The counted size of a search: the observed total, the estimator evidence, or an empty result.</summary>
    private readonly record struct SearchCount(
        long? Observed,
        ScimSearchTotal? Evidence,
        bool Empty
    );
}
