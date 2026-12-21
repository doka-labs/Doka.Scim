namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimSetStore<TContext>
{
    private static string DisclosureKey(
        ScimSetFeed feed
    ) => ScimIdentityReservation.KeyFor(
        "SET-disclosure",
        feed.DisclosureRevision is null
            ? "default"
            : "revision",
        feed.DisclosureRevision ?? string.Empty);

    private Task<(List<T> Items, bool MoreAvailable)> ReadPageAsync<T>(
        ScimSetFeed feed,
        int maximum,
        int maximumBytes,
        Func<ScimSetItem, T?> open,
        CancellationToken cancellationToken
    )
        where T : class
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximum);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(maximum, int.MaxValue);
        var scope = FeedKey(feed, false);
        var disclosure = DisclosureKey(feed);

        return _owner.RunMutationAsync(
            feed.Scope,
            async _ =>
            {
                var available = _db
                    .Set<ScimSetDelivery>()
                    .Where(row => row.Feed == scope
                        && row.Acknowledged == null
                        && row.Ended == null
                        && row.Lease == null
                        && !row.ReceiverError
                        && row.Content != null
                        && row.DisclosureKey == disclosure);

                var page = new PageRead<T>(maximum, maximumBytes, open);
                await page
                    .ReadAsync(available, cancellationToken)
                    .ConfigureAwait(false);

                var attempted = page.Attempted;
                if (attempted.Count != 0)
                {
                    await available
                        .Where(entry => attempted.Contains(entry.Key))
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(entry => entry.Attempted, true),
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                return (page.Results, page.More);
            },
            null,
            cancellationToken);
    }

    /// <summary>Returns how many leading candidates fit the byte budget; the first candidate always fits.</summary>
    private static int FittingCandidates(
        PageCandidate[] candidates,
        int maximumBytes
    )
    {
        long bytes = 0;
        var count = 0;
        foreach (var candidate in candidates)
        {
            if (count != 0
                && bytes + candidate.Bytes > maximumBytes)
            {
                break;
            }

            bytes += candidate.Bytes;
            count++;
        }

        return count;
    }

    private Task<bool> ConfirmCoreAsync(
        ScimSetFeed feed,
        ScimSetPoll poll,
        CancellationToken cancellationToken
    )
    {
        var scope = FeedKey(feed, false);

        return _owner.RunMutationAsync(
            feed.Scope,
            async _ =>
            {
                var pending = _db
                    .Set<ScimSetDelivery>()
                    .Where(row => row.Feed == scope && row.Attempted && row.Acknowledged == null);

                foreach (var batch in poll
                    .Acknowledged
                    .Concat(poll.Errors.Keys)
                    .Chunk(128))
                {
                    await ConfirmBatchAsync(feed, poll, scope, pending, batch, cancellationToken)
                        .ConfigureAwait(false);
                }

                return true;
            },
            null,
            cancellationToken);
    }

    /// <summary>Records the acknowledgments, late acknowledgments and receiver errors of one batch of polled event
    /// ids.</summary>
    private async Task ConfirmBatchAsync(
        ScimSetFeed feed,
        ScimSetPoll poll,
        string scope,
        IQueryable<ScimSetDelivery> pending,
        string[] batch,
        CancellationToken cancellationToken
    )
    {
        var requested = new Dictionary<string, string>(batch.Length, StringComparer.Ordinal);
        foreach (var id in batch)
        {
            requested[id] = ScimIdentityReservation.KeyFor(scope, feed.Issuer, id);
        }

        var keys = requested.Values.ToArray();
        var candidates = await ScimRowLocking
            .Exclusive(_db, pending.Where(row => keys.Contains(row.Key)))
            .Select(row => new ConfirmCandidate(row.Key, row.Feed, row.Id, row.Ended, row.LateAcknowledged))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        List<string> accepted = [];
        List<string> late = [];
        List<string> rejected = [];
        foreach (var row in candidates)
        {
            var error = poll.Errors.ContainsKey(row.Id);
            if (row.Feed != scope
                || !requested.TryGetValue(row.Id, out var key)
                || key != row.Key
                || (row.Ended.HasValue && (error || row.LateAcknowledged.HasValue)))
            {
                continue;
            }

            if (row.Ended.HasValue)
            {
                late.Add(row.Key);
            }
            else if (error)
            {
                rejected.Add(row.Key);
            }
            else
            {
                accepted.Add(row.Key);
            }
        }

        await MarkConfirmedAsync(pending, accepted, late, rejected, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task MarkConfirmedAsync(
        IQueryable<ScimSetDelivery> pending,
        List<string> accepted,
        List<string> late,
        List<string> rejected,
        CancellationToken cancellationToken
    )
    {
        var now = _clock.GetUtcNow()
            .UtcTicks;

        if (accepted.Count > 0)
        {
            await pending
                .Where(row => accepted.Contains(row.Key) && row.Ended == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Acknowledged, now), cancellationToken)
                .ConfigureAwait(false);
        }

        if (late.Count > 0)
        {
            await pending
                .Where(row => late.Contains(row.Key) && row.Ended != null && row.LateAcknowledged == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LateAcknowledged, now), cancellationToken)
                .ConfigureAwait(false);
        }

        if (rejected.Count > 0)
        {
            await pending
                .Where(row => rejected.Contains(row.Key) && row.Ended == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ReceiverError, true), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Reads one page of available events in creation order within the item and byte budgets and collects
    /// the events whose first attempt must be recorded.</summary>
    private sealed class PageRead<T>
        where T : class
    {
        private readonly int _maximum;
        private readonly int _maximumBytes;
        private readonly Func<ScimSetItem, T?> _open;
        private long _total = 31;

        internal PageRead(
            int maximum,
            int maximumBytes,
            Func<ScimSetItem, T?> open
        )
        {
            _maximum = maximum;
            _maximumBytes = maximumBytes;
            _open = open;
        }

        internal List<T> Results { get; } = [];

        internal List<string> Attempted { get; } = [];

        internal bool More { get; private set; }

        internal async Task ReadAsync(
            IQueryable<ScimSetDelivery> available,
            CancellationToken cancellationToken
        )
        {
            var query = available;
            while (!More)
            {
                // WHY: Publications can share their creation time; the stage keeps the order they were staged in.
                var candidates = await query
                    .OrderBy(row => row.Created)
                    .ThenBy(row => row.Stage)
                    .ThenBy(row => row.Key)
                    .Take(32)
                    .Select(row => new PageCandidate(
                        row.Key,
                        row.Created,
                        row.Stage,
                        EF.Property<byte[]>(row, nameof(ScimSetDelivery.Content))
                            .Length))
                    .ToArrayAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (candidates.Length == 0)
                {
                    break;
                }

                var count = FittingCandidates(candidates, _maximumBytes);
                var keys = candidates
                    .Take(count)
                    .Select(candidate => candidate.Key)
                    .ToArray();

                var batch = await available
                    .Where(row => keys.Contains(row.Key))
                    .OrderBy(row => row.Created)
                    .ThenBy(row => row.Stage)
                    .ThenBy(row => row.Key)
                    .Select(row => new PageRow(
                        row.Key,
                        row.Id,
                        EF.Property<byte[]>(row, nameof(ScimSetDelivery.Content)),
                        row.TransportSize,
                        row.Attempted))
                    .ToArrayAsync(cancellationToken)
                    .ConfigureAwait(false);

                Add(batch);
                var last = candidates[count - 1];
                query = available.Where(row => row.Created > last.Created
                    || (row.Created == last.Created
                        && (row.Stage > last.Stage || (row.Stage == last.Stage && row.Key.CompareTo(last.Key) > 0))));
            }
        }

        private void Add(
            PageRow[] batch
        )
        {
            foreach (var row in batch)
            {
                var item = _open(new ScimSetItem(row.Id, row.Content));
                if (item is null)
                {
                    continue;
                }

                var size = row.TransportSize > 0
                    ? row.TransportSize
                    : row.Content.Length + 6L * row.Id.Length + 8;

                if (Results.Count == _maximum
                    || (Results.Count != 0 && _total + size > _maximumBytes))
                {
                    More = true;

                    return;
                }

                _total += size;
                Results.Add(item);
                if (!row.Attempted)
                {
                    Attempted.Add(row.Key);
                }
            }
        }
    }

    /// <summary>The stored fields of one available event that a page read opens.</summary>
    private sealed record PageRow(
        string Key,
        string Id,
        byte[] Content,
        int TransportSize,
        bool Attempted
    );

    /// <summary>The stored fields of one polled event that decide its confirmation.</summary>
    private sealed record ConfirmCandidate(
        string Key,
        string Feed,
        string Id,
        long? Ended,
        long? LateAcknowledged
    );
}
