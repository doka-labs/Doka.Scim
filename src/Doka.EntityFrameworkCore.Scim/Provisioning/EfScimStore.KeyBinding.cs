namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private const int KeyBlock = 64;
    private const int KeyLocks = 64;

    /// <summary>
    ///     Names the coordination rows that order the channel writes deciding on the same customer keys, or returns
    ///     null when the unit decides on none.
    /// </summary>
    /// <remarks>
    ///     WHY: Under repeatable read a write that found no resource for a key locks nothing another write of the key
    ///     would meet, and the claim of a creation ends with the first change of the resource. The shared row makes
    ///     the second write wait and then read what the first one committed. Hashing the keys into a fixed number of
    ///     rows per source bounds the table; two keys in one row only wait for each other.
    /// </remarks>
    private string[]? KeyLocksOf(
        ScimProvisioningScope scope
    ) => scope.KeyBinding is { Keys.Count: > 0 } binding && ScimRowLocking.LocksRows(_context)
        ? binding
            .Keys
            .Select(item => ScimIdentityReservation.KeyFor(
                item.Type.Name,
                item.Key.Path,
                item.Key.ComparisonKey(item.Value, _names)))
            .Select(key => int.Parse(key.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) % KeyLocks)
            .Distinct()
            .Select(row => ScimIdentityReservation.KeyFor(
                scope.TenantId,
                scope.SourceId,
                "channel-key/" + row.ToString(CultureInfo.InvariantCulture)))
            .ToArray()
        : null;

    /// <summary>
    ///     Requires every customer key of a channel write to still select the resource the channel resolved it to, and
    ///     a resource of a removal to still be the one the run planned to remove.
    /// </summary>
    /// <param name="scope">The scope of the write, with its key binding.</param>
    /// <param name="current">The stored resource the write changes, or null for a creation.</param>
    /// <param name="cancellationToken">Cancels the searches.</param>
    private async Task RequireKeysAsync(
        ScimProvisioningScope scope,
        (ScimResourceRecord Row, ScimResourceSnapshot Snapshot)? current,
        CancellationToken cancellationToken
    )
    {
        if (scope.KeyBinding is not { } binding)
        {
            return;
        }

        if (current is { } stored
            && binding.Removal is { } removal)
        {
            if (!removal.Holds(stored.Snapshot.Resource, _names))
            {
                throw ScimKeyBindingException.Moved();
            }

            if (removal.Revision is { } planned)
            {
                await RequireOwnChangesAsync(stored.Row, planned, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        foreach (var group in binding
            .Keys
            .Distinct()
            .GroupBy(item => (item.Type.Name, Creates: item is { Id: null, IsAbsent: false }, item.IsAbsent))
            .OrderByDescending(group => group.Key.Creates))
        {
            var (type, key, _, _) = group.First();

            // WHY: The externalId is a column of the resource, so one range over its index answers a whole block. Any
            // other key is a subquery per value, and an engine evaluates a disjunction of those for every resource.
            var size = !group.Key.Creates && key.IsExternalId(type)
                ? KeyBlock
                : 1;

            foreach (var block in group.Chunk(size))
            {
                await RequireKeysAsync(binding.ViewOf(type), block, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Requires every revision of the resource since the plan to come from an operation of the run itself.
    /// </summary>
    /// <remarks>
    ///     WHY: Every advance of a revision has a journal entry with that revision, so a gap means that the entry was
    ///     removed by its retention or is not visible yet. Neither proves who changed the resource.
    /// </remarks>
    private async Task RequireOwnChangesAsync(
        ScimResourceRecord row,
        ScimPlannedRevision planned,
        CancellationToken cancellationToken
    )
    {
        if (planned.Revision is not { } revision)
        {
            throw ScimKeyBindingException.Changed();
        }

        if (row.Revision == revision)
        {
            return;
        }

        var operations = await _context
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Where(entry => entry.StorageKey == row.StorageKey
                && entry.Revision > revision
                && entry.Revision <= row.Revision)
            .Select(entry => entry.OperationId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (operations.Count != row.Revision - revision
            || !operations.TrueForAll(planned.OwnOperations.Contains))
        {
            throw ScimKeyBindingException.Changed();
        }
    }

    /// <summary>Searches the keys of a block as the channel does, and compares the matches of each key.</summary>
    private async Task RequireKeysAsync(
        ScimIdentitySearchRequest view,
        ScimKeyExpectation[] block,
        CancellationToken cancellationToken
    )
    {
        var type = view.ResourceType;
        var key = block[0].Key;
        var expected = block.ToLookup(item => key.ComparisonKey(item.Value, _names), StringComparer.Ordinal);
        var filter = expected
            .Select(item => KeyFilter(
                key,
                item.First()
                    .Value))
            .Aggregate((left, right) => new ScimLogicalFilter(left, right, false));

        // WHY: One match more than there are keys proves that a key has several; otherwise the page is complete.
        var page = await new EfScimIdentitySearch<TContext>(_context, _names)
            .SearchAsync(
                view with
                {
                    Filter = filter,
                    Count = expected.Count + 1,
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (block[0] is { Id: null, IsAbsent: false })
        {
            if (page.Resources.Count > 0)
            {
                throw ScimKeyBindingException.Exists();
            }

            return;
        }

        if (!block[0].IsAbsent
            && page.Resources.Count > expected.Count)
        {
            throw ScimKeyBindingException.Several();
        }

        var snapshots = page.Snapshots
            ?? throw new InvalidOperationException("The identity search returns the keys of its matches.");

        var found = page
            .Resources
            .Zip(snapshots, (resource, snapshot) => (resource.Id, Key: StoredKey(key, type, snapshot)))
            .ToLookup(match => match.Key, match => match.Id, StringComparer.Ordinal);

        if (block[0].IsAbsent)
        {
            if (page.Resources.Count > 0)
            {
                throw found.Any(match => match.Count() > 1)
                    ? ScimKeyBindingException.Several()
                    : ScimKeyBindingException.Moved();
            }

            return;
        }

        foreach (var item in expected)
        {
            var matches = found[item.Key]
                .ToArray();

            if (matches.Length > 1)
            {
                throw ScimKeyBindingException.Several();
            }

            if (matches.Length == 0
                || item.Any(expectation => expectation.Id != matches[0]))
            {
                throw ScimKeyBindingException.Moved();
            }
        }
    }

    private string StoredKey(
        ScimChannelKey key,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot
    )
    {
        var resource = JsonObject.Create(snapshot.Resource)
            ?? throw new InvalidOperationException("A stored resource is a JSON object.");

        return key.ComparisonKey(
            key.Read(resource, type) ?? throw new InvalidOperationException("A key search returns the key."),
            _names);
    }

    private static ScimFilter KeyFilter(
        ScimChannelKey key,
        string value
    ) => ScimFilterParser.TryParse(key.Filter(value), out var filter, out _)
        ? filter
        : throw new InvalidOperationException("A channel key builds a valid filter.");
}
