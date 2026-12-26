namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimSetStore<TContext>
{
    public Task<bool> ResumeAsync(
        ScimSetFeed feed,
        string eventId,
        Func<ScimSetFeed, string, CancellationToken, Task<Guid?>> verify,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(verify);

        // WHY: A row a push attempt stopped keeps its push budget and replay rules, so only the push resume clears it.
        return new EfScimPushStore<TContext>(_db, _owner, _clock).ResumeCoreAsync(
            feed,
            eventId,
            static row => row.Outcome is not null,
            token => verify(feed, eventId, token),
            cancellationToken);
    }

    internal static string DisclosureKey(
        ScimSetFeed feed
    ) => ScimIdentityReservation.KeyFor(
        "SET-disclosure",
        feed.DisclosureRevision is null
            ? "default"
            : "revision",
        feed.DisclosureRevision ?? string.Empty);

    /// <summary>
    /// Hands out one page of the items that push could also take, in feed order, and marks their first attempt.
    /// </summary>
    private async Task<(List<T> Items, bool MoreAvailable)> ClaimPageAsync<T>(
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

        // WHY: A page holds the same rules as a push lease, so the committed items are numbered first.
        await SequenceFeedAsync(_owner, _db, feed, scope, cancellationToken)
            .ConfigureAwait(false);

        return await _owner
            .RunMutationAsync(
                feed.Scope,
                async (_, unitCancellationToken) =>
                {
                    IQueryable<ScimSetDelivery> Available(
                        IReadOnlyCollection<string> unseen
                    ) => Eligible(_db, scope, false, disclosure, unseen)
                        .Where(row => row.Lease == null
                            && !row.ReceiverError
                            && row.Content != null
                            && row.DisclosureKey == disclosure
                            && !unseen.Contains(row.Key));

                    var page = new PageRead<T>(maximum, maximumBytes, open);
                    await page
                        .ReadAsync(Available, unitCancellationToken)
                        .ConfigureAwait(false);

                    var attempted = page.Attempted;
                    if (attempted.Count != 0)
                    {
                        await _db
                            .Set<ScimSetDelivery>()
                            .Where(entry => entry.Feed == scope && attempted.Contains(entry.Key))
                            .ExecuteUpdateAsync(
                                setters => setters.SetProperty(entry => entry.Attempted, true),
                                unitCancellationToken)
                            .ConfigureAwait(false);
                    }

                    return (page.Results, page.More);
                },
                null,
                cancellationToken)
            .ConfigureAwait(false);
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
            async (_, unitCancellationToken) =>
            {
                var pending = _db
                    .Set<ScimSetDelivery>()
                    .Where(row => row.Feed == scope && row.Attempted && row.Acknowledged == null);

                foreach (var batch in poll
                    .Acknowledged
                    .Concat(poll.Errors.Keys)
                    .Chunk(128))
                {
                    await ConfirmBatchAsync(feed, poll, scope, pending, batch, unitCancellationToken)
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
            // WHY: Each reported error counts as an attempt, so the repair evidence of every resume gets its own key.
            await pending
                .Where(row => rejected.Contains(row.Key) && row.Ended == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.ReceiverError, true)
                        .SetProperty(row => row.Attempt, row => row.Attempt + 1),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Reads one page of available events in feed order within the item and byte budgets and collects
    /// the events whose first attempt must be recorded.</summary>
    private sealed class PageRead<T>
        where T : class
    {
        private readonly HashSet<string> _added = new(StringComparer.Ordinal);
        private readonly int _maximum;
        private readonly int _maximumBytes;
        private readonly Func<ScimSetItem, T?> _open;

        // WHY: Events the receiver cannot open neither join the page nor hold later events of their subject back.
        private readonly List<string> _unseen = [];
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
            Func<IReadOnlyCollection<string>, IQueryable<ScimSetDelivery>> available,
            CancellationToken cancellationToken
        )
        {
            long after = 0;
            while (!More)
            {
                var unseen = _unseen.ToArray();
                var from = after;
                var candidates = await available(unseen)
                    .Where(row => row.DispatchOrder > from)
                    .OrderBy(row => row.DispatchOrder)
                    .Take(32)
                    .Select(row => new PageCandidate(
                        row.Key,
                        row.DispatchOrder ?? 0,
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

                var batch = await available(unseen)
                    .Where(row => keys.Contains(row.Key))
                    .OrderBy(row => row.DispatchOrder)
                    .Select(row => new PageRow(
                        row.Key,
                        row.DispatchOrder ?? 0,
                        row.Id,
                        EF.Property<byte[]>(row, nameof(ScimSetDelivery.Content)),
                        row.TransportSize,
                        row.Attempted))
                    .ToArrayAsync(cancellationToken)
                    .ConfigureAwait(false);

                // WHY: An event the receiver cannot open releases later events of its subject that this read already
                // passed, so the read continues right after the first such event.
                after = Add(batch) ?? candidates[count - 1].Order;
            }
        }

        /// <summary>Adds the opened rows and returns the order of the first row found unseen, if any.</summary>
        private long? Add(
            PageRow[] batch
        )
        {
            long? unseen = null;
            foreach (var row in batch)
            {
                if (_added.Contains(row.Key))
                {
                    continue;
                }

                var item = _open(new ScimSetItem(row.Id, row.Content));
                if (item is null)
                {
                    _unseen.Add(row.Key);
                    unseen ??= row.Order;
                    continue;
                }

                var size = row.TransportSize > 0
                    ? row.TransportSize
                    : row.Content.Length + 6L * row.Id.Length + 8;

                if (Results.Count == _maximum
                    || (Results.Count != 0 && _total + size > _maximumBytes))
                {
                    More = true;

                    return unseen;
                }

                _total += size;
                Results.Add(item);
                _added.Add(row.Key);
                if (!row.Attempted)
                {
                    Attempted.Add(row.Key);
                }
            }

            return unseen;
        }
    }

    /// <summary>The stored fields of one available event that a page read opens.</summary>
    private sealed record PageRow(
        string Key,
        long Order,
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
