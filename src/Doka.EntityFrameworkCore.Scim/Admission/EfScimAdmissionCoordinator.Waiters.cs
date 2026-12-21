namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimAdmissionCoordinator<TContext>
{
    private const int StaleRenewals = 4;
    private readonly Lock _watchGate = new();
    private readonly Dictionary<Guid, (long Beat, long Seen)> _watched = [];
    private static TimeSpan ShortestRenewal => TimeSpan.FromMilliseconds(50);
    private static TimeSpan LongestRenewal => TimeSpan.FromSeconds(1);

    // WHY: The wall clocks of two hosts are not comparable, so no host judges the deadline of another host's
    // waiter by its own wall clock. A waiter of this instance ends at the deadline this instance stored. A waiter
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
            var gone = _watched
                .Keys
                .Where(id => !state.Pending.Exists(w => w.Id == id))
                .ToArray();

            foreach (var id in gone)
            {
                _watched.Remove(id);
            }

            var removed = state.Pending.RemoveAll(w => w.Id == entering || w.Owner == _owner
                ? w.Deadline <= now
                : HasEnded(state, w, seen));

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

    private bool HasEnded(
        Ledger state,
        Waiter waiter,
        long seen
    )
    {
        var wait = waiter.Wait;
        var mark = state.Marks.GetValueOrDefault(waiter.Owner);

        var beat = mark?.Beat ?? 0;
        if (!_watched.TryGetValue(waiter.Id, out var watch)
            || watch.Beat != beat)
        {
            _watched[waiter.Id] = watch = (beat, seen);
        }

        // WHY: Both instants come from the clock of the waiter's own host, so their difference is a duration.
        var left = mark is null
            ? wait
            : waiter.Deadline - mark.At;

        var stale = RenewalInterval(wait) * StaleRenewals;

        return _clock.GetElapsedTime(watch.Seen, seen)
            >= (left < stale
                ? left
                : stale);
    }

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

        // WHY: A wall clock that was set back must not stop the renewals.
        if (mark is not null
            && now >= mark.At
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

    /// <summary>The sign of life of one host with waiters: a counter and the host's own time of writing it.</summary>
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
