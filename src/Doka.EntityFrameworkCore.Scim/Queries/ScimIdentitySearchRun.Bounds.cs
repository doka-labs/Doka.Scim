namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimIdentitySearchRun
{
    private async Task<IQueryable<ScimSearchRow>> LimitKeysAsync(
        IQueryable<ScimSearchRow> rows,
        IQueryable<ScimSearchRow> edges,
        CancellationToken cancellationToken
    )
    {
        var descending = _request.Descending != _request.Backward;
        if (_after is { Missing: false } after)
        {
            rows = ScimIdentitySearchOrder.FromKey(rows, _order, descending, after.Bucket);
            edges = ScimIdentitySearchOrder.FromKey(edges, _order, descending, after.Bucket);
        }

        // WHY: The index orders the rows by the sort key alone, and the page also orders equal keys. PostgreSQL and
        // SQLite sort only the rows of one key and stop at the limit. MariaDB and MySQL sort by a rank subquery, and
        // SQL Server sorts all remaining rows, so both need the end of the page first. A filter can make this
        // additional read as large as the page read itself.
        var readsEveryRemainingRow = _provider is "Doka.EntityFrameworkCore.MySql"
            or "Microsoft.EntityFrameworkCore.SqlServer";

        if (!readsEveryRemainingRow
            || _request.Filter is not null
            || _request.Count == int.MaxValue)
        {
            return rows;
        }

        // WHY: The bound keeps every row with the key of the look-ahead row, so the exact order of the page decides
        // between them.
        var edge = await ScimIdentitySearchOrder
            .ReadEdgeAsync(
                edges,
                _order,
                descending,
                _request.Backward,
                _after,
                _request.Count,
                _collation,
                cancellationToken)
            .ConfigureAwait(false);

        return edge is { } key
            ? ScimIdentitySearchOrder.FromKey(rows, _order, !descending, key)
            : rows;
    }

    // WHY: The remarks of InventoryRange name the reason. A filter can select the rows through another index, for which
    // an equality is the better start.
    private bool ReadsEdgesByRange() => _provider == "Doka.EntityFrameworkCore.MySql"
        && _request.Filter is null
        && (UsesKeyIndex() || UsesTextIndex(0));

    // WHY: A channel keeps its own modification times in another table, which the index of the resources cannot order.
    private bool UsesKeyIndex() => (_order is ScimSearchField.Id or ScimSearchField.Created
            || (_order == ScimSearchField.Modified && _request.Scope.ChannelId is null))
        && HasPlainSort();

    // WHY: Every page sorts the rows without a value behind or before all others, an order no index has. The extra read
    // that finds the page edge would visit every row of a filtered or combined search, so those pages stay unlimited.
    private bool UsesTextIndex(
        long offset
    ) => _order is ScimSearchField.ExternalId or ScimSearchField.DisplayName
        && HasPlainSort()
        && _requests.Count == 1
        && _request.Filter is null
        && _request.Count < int.MaxValue
        && offset == 0;

    private async Task<bool> HasOppositeRowsAsync(
        IQueryable<ScimSearchRow> rows,
        List<ScimSearchPageRow> result,
        CancellationToken cancellationToken
    )
    {
        var opposite = OppositeRows(rows, result);
        if (!UsesKeyIndex())
        {
            return await opposite
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Several indexes start with the inventory. Without an order the database may choose one of the others and
        // read every row before the first match.
        return await ScimIdentitySearchOrder
            .OrderKeys(opposite.Select(item => item.Row), _order, _request.Descending == _request.Backward)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) is not null;
    }
}
