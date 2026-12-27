namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimAdmissionCoordinator<TContext>
{
    private const int StaleRenewals = 4;
    private readonly Lock _watchGate = new();
    private readonly Dictionary<Guid, (long Beat, TimeSpan Left, long Seen)> _watched = [];
    private long _processedRevision;

    private static TimeSpan ShortestRenewal => TimeSpan.FromMilliseconds(50);
    private static TimeSpan LongestRenewal => TimeSpan.FromSeconds(1);

    // WHY: The clocks of two hosts are not comparable, so no host judges the deadline of another host's
    // waiter by its own clock. A waiter of this instance ends at the deadline this instance stored. A waiter
    // of another instance ends only on elapsed time this instance measured itself: either its host has not
    // renewed its mark for the stale time, so the host is gone, or the wait that was left when the host wrote
    // the mark has run out since this instance first saw that mark.
    private bool RemoveEnded(
        Ledger state,
        Guid entering,
        DateTimeOffset now
    )
    {
        lock (_watchGate)
        {
            var seen = _clock.GetTimestamp();
            if (IsCurrent(state))
            {
                Observe(state, seen);
            }

            var removed = state.Pending.RemoveAll(w => w.Id == entering || w.Owner == _owner
                ? w.Deadline <= now
                : HasEnded(w, seen));

            var idle = state
                .Marks
                .Keys
                .Where(owner => !state.Pending.Exists(w => w.Owner == owner))
                .ToArray();

            foreach (var owner in idle)
            {
                state.Marks.Remove(owner);
            }

            return removed != 0;
        }
    }

    private long ReadProcessedRevision()
    {
        lock (_watchGate)
        {
            return _processedRevision;
        }
    }

    // WHY: Reads that overlap can be processed in another order than they were read. A state older than the processed
    // one must neither drop nor restart an observation, or a stopped host's waiter would keep its place longer. A
    // read that began after a revision was processed cannot return an older one, unless the database was restored;
    // the observations then follow the restored state.
    private bool IsCurrent(
        Ledger state
    )
    {
        if (state.Revision < _processedRevision
            && state.Revision >= state.ProcessedBeforeRead)
        {
            return false;
        }

        _processedRevision = state.Revision;

        return true;
    }

    /// <summary>Drops the observations of departed waiters and starts one for each new waiter or mark.</summary>
    private void Observe(
        Ledger state,
        long seen
    )
    {
        var gone = _watched
            .Keys
            .Where(id => !state.Pending.Exists(w => w.Id == id))
            .ToArray();

        foreach (var id in gone)
        {
            _watched.Remove(id);
        }

        foreach (var waiter in state.Pending.Where(w => w.Owner != _owner))
        {
            var beat = state.Marks.GetValueOrDefault(waiter.Owner)
                    ?.Beat
                ?? 0;

            if (!_watched.TryGetValue(waiter.Id, out var watch)
                || watch.Beat != beat)
            {
                _watched[waiter.Id] = (beat, LeftAtMark(state, waiter), seen);
            }
        }
    }

    private bool HasEnded(
        Waiter waiter,
        long seen
    )
    {
        // WHY: Only a state older than the processed one can hold a waiter without an observation.
        if (!_watched.TryGetValue(waiter.Id, out var watch))
        {
            return false;
        }

        var stale = RenewalInterval(waiter.Wait) * StaleRenewals;

        return _clock.GetElapsedTime(watch.Seen, seen)
            >= (watch.Left < stale
                ? watch.Left
                : stale);
    }

    // WHY: Both instants come from the clock of the waiter's own host, so their difference is a duration.
    private static TimeSpan LeftAtMark(
        Ledger state,
        Waiter waiter
    ) => state.Marks.GetValueOrDefault(waiter.Owner) is { } mark
        ? waiter.Deadline - mark.At
        : waiter.Wait;

    /// <summary>
    ///     Renews the mark of this host when the waiter's renewal interval has passed since the last one.
    /// </summary>
    private bool MarkAlive(
        Ledger state,
        Waiter waiter,
        DateTimeOffset now
    )
    {
        var mark = state.Marks.GetValueOrDefault(_owner);

        if (mark is not null
            && now - mark.At < RenewalInterval(waiter.Wait))
        {
            return false;
        }

        state.Marks[_owner] = new Mark(checked((mark?.Beat ?? 0) + 1), now);

        return true;
    }

    private static TimeSpan RenewalInterval(
        TimeSpan wait
    )
    {
        var interval = wait / 8;
        if (interval < ShortestRenewal)
        {
            return ShortestRenewal;
        }

        return interval > LongestRenewal
            ? LongestRenewal
            : interval;
    }

    /// <summary>
    ///     The sign of life of one host with waiters: a counter and the host's own steady time of writing it.
    /// </summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Mark(
        long Beat,
        DateTimeOffset At
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Waiter(
        Guid Id,
        DateTimeOffset Deadline,
        Guid Owner,
        TimeSpan Wait
    );
}
