namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimIdentitySearchRun
{
    private readonly List<ScimSearchVersionCandidates> _versionQueries = [];
    private ScimSearchBoundary? _after;
    private ScimSearchField _order;

    /// <summary>Selects the page order and composes the authorized, sorted row query of all branches.</summary>
    public ScimSearchRows ComposeQuery()
    {
        _order = SelectOrder();
        _after = ScimSearchBoundary.Parse(_request.After, _order, _version && _metadata.Count > 0, _textOrder);
        var predicate = ScimSearchArms.Create(
            _branches.Where(arm => !_excluded.Contains(arm.Key)),
            _names,
            _collation,
            _context,
            _multiple,
            _devices,
            _versionQueries);

        var resources = InventoryResources();
        var wireBranches = _versionQueries
            .Where(query => query.UsesWireVersion)
            .Select(query => query.Branch)
            .Concat(_branches.Where(branch => _version && _metadata.ContainsKey(branch.Key)))
            .Distinct()
            .ToArray();

        var rows = AuthorizedRows(resources, wireBranches, predicate);
        var sorted = JoinSorts(rows);
        var edges = ReadsEdgesByRange()
            ? AuthorizedRows(InventoryRange(), wireBranches, predicate)
            : sorted;

        return new ScimSearchRows(resources, sorted, edges, rows, wireBranches);
    }

    private IQueryable<ScimSearchRow> AuthorizedRows(
        IQueryable<ScimResourceRecord> resources,
        ScimSearchBranch[] wireBranches,
        Expression<Func<ScimSearchRow, bool>> predicate
    )
    {
        var rows = ScimSearchBranches.Assign(JoinUsers(resources), _branches, _collation);
        foreach (var wireBranch in wireBranches)
        {
            rows = ScimVersionValueQuery.Attach(_context, rows, wireBranch);
        }

        return rows.Where(predicate);
    }

    private ScimSearchField SelectOrder()
    {
        if (_selectedField is { } selected)
        {
            return selected;
        }

        if (_typedTypes.Count == 0
            && _constants.Count == 0
            && _metadata.Count == 0
            && _membershipSort.Count == 0
            && _managerSort.Count == 0)
        {
            return ScimSearchField.Id;
        }

        return _sortType == ScimAttributeType.Boolean
            ? ScimSearchField.Active
            : ScimSearchField.Typed;
    }

    private IQueryable<ScimResourceRecord> InventoryResources()
    {
        var digest = InventoryDigest();

        return ScopedResources()
            .Where(item => item.InventoryDigest == digest);
    }

    /// <summary>Selects the resources of the inventory by a range of one digest instead of an equality.</summary>
    /// <remarks>
    ///     WHY: MariaDB 10.11 looks up an equality through the first column of an index alone when it expects more rows
    ///     behind the cursor than in an average inventory. It then starts at the end of the inventory instead of at the
    ///     cursor. A range has no such lookup, so the read enters the index at the cursor.
    /// </remarks>
    private IQueryable<ScimResourceRecord> InventoryRange()
    {
        var digest = InventoryDigest();

        return ScopedResources()
            .Where(item => item.InventoryDigest.CompareTo(digest) >= 0 && item.InventoryDigest.CompareTo(digest) <= 0);
    }

    private IQueryable<ScimResourceRecord> ScopedResources()
    {
        var scopeKey = ScimIdentitySearchKeys.Inventory(_request.Scope);
        var collation = _collation;

        return _context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(item => EF.Functions.Collate(item.InventoryKey, collation) == scopeKey);
    }

    private string InventoryDigest() => ScimIdentityReservation.KeyFor(
        _request.Scope.TenantId,
        _request.Scope.SourceId,
        string.Empty);

    private IQueryable<ScimSearchRow> JoinUsers(
        IQueryable<ScimResourceRecord> resources
    )
    {
        var users = _context
            .Set<ScimUser>()
            .AsNoTracking();

        if (_request.Scope.ChannelId is { } channel)
        {
            return JoinChannel(resources, users, channel);
        }

        return from record in resources
            join u in users on record.StorageKey equals u.StorageKey into matches
            from user in matches.DefaultIfEmpty()
            select new ScimSearchRow
            {
                Branch = record.ScopeTypeKey,
                WireVersion = null,
                UsesTypedSort = false,
                TypedSort = null,
                TypedBucket = 0,
                Resource = record,
                Revision = record.Revision,
                ModifiedUtcTicks = record.ModifiedUtcTicks,
                VersionToken = record.VersionToken,
                UserName = user == null
                    ? null
                    : user.UserName,
                Active = user == null
                    ? null
                    : user.Active,
                UserNameMatch = user == null
                    ? null
                    : user.UserNameMatch,
                UserNameSort = user == null
                    ? null
                    : user.UserNameSort,
                UserNameBucket = user == null
                    ? null
                    : user.UserNameBucket,
            };
    }

    /// <summary>
    ///     Joins the version row of the requesting channel; a channel without a row receives the base values of the
    ///     resource.
    /// </summary>
    private IQueryable<ScimSearchRow> JoinChannel(
        IQueryable<ScimResourceRecord> resources,
        IQueryable<ScimUser> users,
        string channel
    )
    {
        var versions = _context
            .Set<ScimChannelVersionRecord>()
            .AsNoTracking()
            .Where(version => version.ChannelId == channel);

        return from record in resources
            join u in users on record.StorageKey equals u.StorageKey into matches
            from user in matches.DefaultIfEmpty()
            join v in versions on record.StorageKey equals v.StorageKey into channelVersions
            from version in channelVersions.DefaultIfEmpty()
            select new ScimSearchRow
            {
                Branch = record.ScopeTypeKey,
                WireVersion = null,
                UsesTypedSort = false,
                TypedSort = null,
                TypedBucket = 0,
                Resource = record,
                Revision = version == null
                    ? record.ChannelBaseRevision
                    : version.Revision,
                ModifiedUtcTicks = version == null
                    ? record.ChannelBaseModifiedUtcTicks
                    : version.ModifiedUtcTicks,
                VersionToken = version == null
                    ? record.ChannelBaseVersionToken
                    : version.VersionToken,
                UserName = user == null
                    ? null
                    : user.UserName,
                Active = user == null
                    ? null
                    : user.Active,
                UserNameMatch = user == null
                    ? null
                    : user.UserNameMatch,
                UserNameSort = user == null
                    ? null
                    : user.UserNameSort,
                UserNameBucket = user == null
                    ? null
                    : user.UserNameBucket,
            };
    }

    private IQueryable<ScimSearchRow> JoinSorts(
        IQueryable<ScimSearchRow> rows
    )
    {
        if (_metadata.Count > 0)
        {
            rows = ScimSearchMetadata.WithKeys(rows, _metadata, _version, _textOrder);
        }

        if (_constants.Count > 0)
        {
            rows = ScimTypedSort.WithConstants(rows, _constants);
        }

        if (_typedFields.Count > 0)
        {
            rows = ScimTypedSort.Join(_context, rows, [.. _typedFields], [.. _typedTypes]);
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _membershipSort.Count; index++)
        {
            var (branch, child) = _membershipSort[index];
            rows = ScimMembershipSort.Join(_context, rows, branch.Request, child, _collation, branch.Key);
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _managerSort.Count; index++)
        {
            rows = ScimManagerDisplaySort.Join(_context, rows, _managerSort[index]);
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _restrictedSorts.Count; index++)
        {
            var (branch, field, parents) = _restrictedSorts[index];
            rows = ScimTypedSort.JoinReadable(_context, rows, branch, field, parents);
        }

        return rows;
    }
}
