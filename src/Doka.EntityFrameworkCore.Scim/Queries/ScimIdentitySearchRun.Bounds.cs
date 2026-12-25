namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimIdentitySearchRun
{
    private async Task<IQueryable<ScimSearchRow>> LimitTimesAsync(
        IQueryable<ScimSearchRow> rows,
        CancellationToken cancellationToken
    )
    {
        var descending = _request.Descending != _request.Backward;
        if (_after is { Missing: false } after)
        {
            rows = ScimIdentitySearchOrder.FromTime(rows, _order, descending, after.Bucket);
        }

        // WHY: MariaDB and MySQL sort by a rank subquery and so read every remaining row before the limit applies. The
        // other engines stop reading the index at the limit. A filter can make the additional read as large as the page
        // read itself.
        return _provider == "Doka.EntityFrameworkCore.MySql" && _request.Filter is null && _request.Count < int.MaxValue
            ? await ScimIdentitySearchOrder
                .LimitTimesAsync(
                    rows,
                    _order,
                    descending,
                    _request.Backward,
                    _after,
                    _request.Count,
                    _collation,
                    cancellationToken)
                .ConfigureAwait(false)
            : rows;
    }

    // WHY: A channel keeps its own modification times in another table, which the index of the resources cannot order.
    private bool UsesTimeIndex(
        long offset
    ) => (_order == ScimSearchField.Created || (_order == ScimSearchField.Modified && _request.Scope.ChannelId is null))
        && HasPlainSort()
        && offset == 0;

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
        if (!UsesTimeIndex(0))
        {
            return await opposite
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Several indexes start with the inventory. Without an order the database may choose one of the others and
        // read every row before the first match.
        return await ScimIdentitySearchOrder
            .OrderTimes(opposite.Select(item => item.Row), _order, _request.Descending == _request.Backward)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) is not null;
    }
}
