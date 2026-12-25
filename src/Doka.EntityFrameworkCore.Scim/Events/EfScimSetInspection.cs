namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class EfScimSetInspection<TContext> : IScimSetInspectionStore
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly TContext _db;

    public EfScimSetInspection(
        TContext db,
        TimeProvider clock
    )
    {
        _db = db;
        _clock = clock;
    }

    public async Task<ScimSetBacklog> ReadBacklogAsync(
        ScimSetFeed feed,
        bool serialized,
        CancellationToken cancellationToken
    )
    {
        var scope = EfScimSetStore<TContext>.FeedKey(feed, false);
        var ended = await _db
            .Set<ScimSetDelivery>()
            .CountAsync(row => row.Feed == scope && row.Ended != null && !row.HistoryRemoved, cancellationToken)
            .ConfigureAwait(false);

        var open = await Open(scope)
            .GroupBy(row => row.Feed)
            .Select(group => new
            {
                Blocked = group.Count(row => row.Reason != null),
                Leased = group.Count(row => row.Reason == null && row.Lease != null),
                Stopped = group.Count(row => row.Reason == null && row.Lease == null && row.ReceiverError),
                Pending = group.Count(row => row.Reason == null && row.Lease == null && !row.ReceiverError),
                Unnumbered = group.Count(row
                    => row.Reason == null && row.Lease == null && !row.ReceiverError && row.DispatchOrder == null),
                Oldest = group.Min(row => row.Created),
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (open is null)
        {
            return new ScimSetBacklog(
                0,
                0,
                0,
                0,
                0,
                ended,
                null);
        }

        var eligible = await EfScimSetStore<TContext>
            .Eligible(_db, scope, serialized)
            .CountAsync(row => row.Reason == null && row.Lease == null && !row.ReceiverError, cancellationToken)
            .ConfigureAwait(false);

        // WHY: An event without a position gets it from the next push or poll, which then decides whether it waits for
        // another event. The two reads are not one snapshot, so the difference is bounded.
        var waiting = Math.Min(open.Pending, eligible + open.Unnumbered);

        return new ScimSetBacklog(
            waiting,
            open.Leased,
            open.Pending - waiting,
            open.Stopped,
            open.Blocked,
            ended,
            Since(open.Oldest));
    }

    public async Task<IReadOnlyList<ScimSetHeldEvent>> ListHeldAsync(
        ScimSetFeed feed,
        bool serialized,
        int maximum,
        long? after,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var scope = EfScimSetStore<TContext>.FeedKey(feed, false);
        var start = after ?? long.MinValue;
        var open = Open(scope);
        var eligible = EfScimSetStore<TContext>.Eligible(_db, scope, serialized);
        var rows = await open
            .Where(row => row.DispatchOrder > start
                && row.Lease == null
                && (row.Reason != null || row.ReceiverError || !eligible.Any(item => item.Key == row.Key)))
            .OrderBy(row => row.DispatchOrder)
            .Take(maximum)
            .Select(row => new
            {
                row.Id,
                row.Transaction,
                row.SubjectUri,
                row.Created,
                row.DispatchOrder,
                row.Reason,
                row.ReceiverError,
                row.Attempt,
                row.Outcome,
                Followers = open.Count(later => later.DispatchOrder > row.DispatchOrder
                    && (serialized
                        || row.SubjectUri == null
                        || later.SubjectUri == null
                        || later.SubjectUri == row.SubjectUri)),
            })
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(row => new ScimSetHeldEvent(
                row.Id,
                row.Transaction,
                row.SubjectUri,
                new DateTimeOffset(row.Created, TimeSpan.Zero),
                row.DispatchOrder ?? 0,
                Hold(row.Reason, row.ReceiverError),
                row.Reason,
                row.Attempt,
                (ScimPushResult?)row.Outcome,
                row.Followers))
            .ToArray();
    }

    public async Task<ScimPushCapacity> ReadCapacityAsync(
        ScimPushPolicy policy,
        IReadOnlyCollection<ScimSetFeed> feeds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(feeds);
        policy.Validate();
        var slots = ScimPushSlots.Of(policy);
        var installations = slots.Installations;
        var receivers = slots.Receivers;
        var now = _clock.GetUtcNow()
            .UtcTicks;

        var occupied = _db
            .Set<ScimSetDelivery>()
            .Where(row => row.Installation != null && installations.Contains(row.Installation) && row.Lease != null);

        var grouped = occupied.Where(row => row.Receiver != null && receivers.Contains(row.Receiver));
        var installationOccupied = await occupied
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        var installationExpired = await occupied
            .CountAsync(row => row.Deadline <= now, cancellationToken)
            .ConfigureAwait(false);

        var receiverOccupied = await grouped
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        var receiverExpired = await grouped
            .CountAsync(row => row.Deadline <= now, cancellationToken)
            .ConfigureAwait(false);

        var waiting = 0;
        long? oldest = null;
        foreach (var feed in feeds)
        {
            var scope = EfScimSetStore<TContext>.FeedKey(feed, false);
            var due = await EfScimSetStore<TContext>
                .Eligible(_db, scope, policy.SerializeFeed)
                .Where(row => row.Reason == null
                    && row.Lease == null
                    && !row.ReceiverError
                    && (row.NextAttempt == null || row.NextAttempt <= now))
                .GroupBy(row => row.Feed)
                .Select(group => new
                {
                    Count = group.Count(),
                    Oldest = group.Min(row => row.NextAttempt ?? row.Created),
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (due is not null)
            {
                waiting += due.Count;
                oldest = Math.Min(oldest ?? due.Oldest, due.Oldest);
            }
        }

        return new ScimPushCapacity(
            installationOccupied,
            installationExpired,
            policy.InstallationLimit,
            receiverOccupied,
            receiverExpired,
            policy.ReceiverLimit,
            waiting,
            oldest is { } first
                ? Since(first)
                : null);
    }

    public async Task<ScimSetRetentionStatus> ReadRetentionAsync(
        ScimSetFeed? feed,
        ScimSetTransportOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        var now = _clock.GetUtcNow();
        var rows = _db
            .Set<ScimSetDelivery>()
            .AsNoTracking();

        if (feed is not null)
        {
            var outgoing = EfScimSetStore<TContext>.FeedKey(feed, false);
            var incoming = EfScimSetStore<TContext>.FeedKey(feed, true);
            rows = rows.Where(row => row.Feed == outgoing || row.Feed == incoming);
        }

        var originals = await ScimDueRows
            .ReadAsync(
                EfScimSetStore<TContext>
                    .DueOriginals(rows, (now - options.RecoveryWindow).UtcTicks)
                    .Select(row => row.Acknowledged),
                options.RecoveryWindow,
                cancellationToken)
            .ConfigureAwait(false);

        var received = await ScimDueRows
            .ReadAsync(
                EfScimSetProcessing<TContext>
                    .DueOriginals(rows, (now - options.ReceiverHold).UtcTicks)
                    .Select(row => row.Releasable),
                options.ReceiverHold,
                cancellationToken)
            .ConfigureAwait(false);

        var evidence = await ScimDueRows
            .ReadAsync(
                EfScimSetProcessing<TContext>
                    .DueEvidence(rows, (now - options.HistoryLifetime).UtcTicks)
                    .Select(row => row.Processed ?? row.Acknowledged ?? row.Ended),
                options.HistoryLifetime,
                cancellationToken)
            .ConfigureAwait(false);

        return new ScimSetRetentionStatus(
            originals.Count,
            originals.Oldest,
            received.Count,
            received.Oldest,
            evidence.Count,
            evidence.Oldest);
    }

    private IQueryable<ScimSetDelivery> Open(
        string feed
    ) => _db
        .Set<ScimSetDelivery>()
        .AsNoTracking()
        .Where(row => row.Feed == feed && row.Acknowledged == null && row.Ended == null);

    private TimeSpan Since(
        long ticks
    ) => TimeSpan.FromTicks(
        Math.Max(
            0,
            _clock.GetUtcNow()
                .UtcTicks
            - ticks));

    private static ScimSetHold Hold(
        string? reason,
        bool stopped
    )
    {
        if (reason is not null)
        {
            return ScimSetHold.BlockedPublication;
        }

        return stopped
            ? ScimSetHold.StoppedDelivery
            : ScimSetHold.Predecessor;
    }
}
