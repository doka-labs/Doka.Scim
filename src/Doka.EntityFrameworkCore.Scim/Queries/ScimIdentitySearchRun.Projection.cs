namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimIdentitySearchRun
{
    private IQueryable<ScimSortRow> Sort(
        IQueryable<ScimSearchRow> pageRows,
        long offset
    ) => ScimIdentitySearchOrder.Apply(
        pageRows,
        _order,
        _request.Descending,
        _after,
        _collation,
        boundedFilesort: _provider == "Doka.EntityFrameworkCore.MySql",
        _request.Backward,
        offset > int.MaxValue
            ? offset
            : 0,
        [.. _absentSort]);

    /// <summary>Lists the branches that may return a field, including the meta container for meta subfields.</summary>
    private string[] Returned(
        string path
    ) => _branches
        .Where(arm => arm.Request.CanReturnField(arm.Request.ResourceType.BaseSchema.Id, path)
            && (!path.StartsWith(ScimAttributeNames.Meta + ".", StringComparison.Ordinal)
                || arm.Request.CanReturnField(arm.Request.ResourceType.BaseSchema.Id, ScimAttributeNames.Meta)))
        .Select(arm => arm.Key)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private IQueryable<ScimSearchPageRow> Project(
        IQueryable<ScimSortRow> sorted,
        long pageOffset
    )
    {
        var name = Returned(ScimAttributeNames.UserName);
        var active = Returned(ScimAttributeNames.Active);
        var display = Returned(ScimAttributeNames.DisplayName);
        var external = Returned(ScimAttributeNames.ExternalId);
        var created = Returned(ScimAttributePaths.MetaCreated);
        var modified = Returned(ScimAttributePaths.MetaLastModified);

        return sorted
            .Skip(
                pageOffset <= int.MaxValue
                    ? (int)pageOffset
                    : 0)
            .Take(
                _request.Count < int.MaxValue
                    ? _request.Count + 1
                    : _request.Count)
            .Select(item => new ScimSearchPageRow
            {
                Branch = item.Row.Branch,
                Id = item.Row.Resource.Id,
                ResourceType = item.Row.Resource.ResourceType,
                UserName = name.Contains(item.Row.Branch)
                    ? item.Row.UserName
                    : null,
                Active = active.Contains(item.Row.Branch)
                    ? item.Row.Active
                    : null,
                Display = display.Contains(item.Row.Branch)
                    ? item.Row.Resource.DisplayName
                    : null,
                External = external.Contains(item.Row.Branch)
                    ? item.Row.Resource.ExternalId
                    : null,
                Created = created.Contains(item.Row.Branch)
                    ? item.Row.Resource.CreatedUtcTicks
                    : 0,
                Modified = modified.Contains(item.Row.Branch)
                    ? item.Row.ModifiedUtcTicks
                    : 0,
                Revision = item.Row.Revision,
                Sort = item.Sort,
                Bucket = item.Bucket,
                Missing = item.Missing,
                IdSort = item.Row.Resource.IdSort,
            });
    }

    /// <summary>
    ///     Drops the look-ahead row, restores the requested direction and reports whether more rows follow.
    /// </summary>
    private bool TrimPage(
        List<ScimSearchPageRow> result
    )
    {
        var more = result.Count > _request.Count;
        if (more)
        {
            result.RemoveAt(_request.Count);
        }

        if (_request.Backward)
        {
            result.Reverse();
        }

        return more;
    }

    private IQueryable<ScimSortRow> OppositeRows(
        IQueryable<ScimSearchRow> rows,
        List<ScimSearchPageRow> result
    )
    {
        var edge = _request.Backward
            ? result[^1]
            : result[0];

        var boundary = new ScimSearchBoundary(edge.Sort, edge.Bucket, edge.Missing, edge.IdSort);
        if (UsesTimeIndex(0))
        {
            rows = ScimIdentitySearchOrder.FromTime(
                rows,
                _order,
                _request.Descending == _request.Backward,
                edge.Bucket);
        }

        // WHY: In ascending direction the rows without a value also follow the edge, so only the other direction has a
        // bound.
        if (UsesTextIndex(0)
            && !edge.Missing
            && _request.Descending == _request.Backward)
        {
            rows = ScimIdentitySearchOrder.FromText(rows, _order, true, edge.Bucket);
        }

        return ScimIdentitySearchOrder.Apply(
            rows,
            _order,
            _request.Descending,
            boundary,
            _collation,
            boundedFilesort: false,
            backward: !_request.Backward,
            missingTypes: [.. _absentSort]);
    }

    private (ScimSearchPosition? Next, ScimSearchPosition? Previous) Navigation(
        List<ScimSearchPageRow> result,
        bool more,
        bool opposite
    )
    {
        var forward = _request.Backward
            ? opposite
            : more;

        var backward = _request.Backward
            ? more
            : opposite;

        return (forward
            ? Position(result[^1])
            : null, backward
            ? Position(result[0])
            : null);
    }

    private ScimSearchPosition Position(
        ScimSearchPageRow row
    ) => new(
        row.Missing
            ? null
            : row.Sort ?? row.Bucket.ToString(CultureInfo.InvariantCulture),
        ScimSearchBoundary.IdKey(row.IdSort, _textOrder));

    private ScimStoredResource[] StoredResources(
        List<ScimSearchPageRow> result
    ) => result
        .Select(item => new ScimStoredResource(
            item.Id,
            item.ResourceType,
            item.UserName,
            item.External,
            ScimResourceProjection.ReturnedDisplayName(_byBranch[item.Branch].ResourceType.BaseSchema.Id, item.Display),
            item.Active,
            new DateTimeOffset(item.Created, TimeSpan.Zero),
            new DateTimeOffset(item.Modified, TimeSpan.Zero),
            item.Revision))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private ScimSearchPosition[] Positions(
        List<ScimSearchPageRow> result
    ) => result
        .Select(Position)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
