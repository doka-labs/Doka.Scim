namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimAdmissionCoordinator<TContext>
{
    private readonly ConcurrentDictionary<Guid, byte> _unreturned = new();

    private ScimAdmissionSnapshot Describe(
        Ledger state,
        Guid[] unreturnedBeforeRead
    )
    {
        TimeSpan? oldestWait;

        // WHY: One lock covers both steps, so the longest wait uses the observations that decided who still waits.
        lock (_watchGate)
        {
            // WHY: The ledger is a private copy, so the ended waiters leave only this reading and not the store.
            RemoveEnded(state, Guid.Empty, SteadyNow());
            oldestWait = OldestWait(state);
        }

        foreach (var id in unreturnedBeforeRead.Where(id => !state.Active.ContainsKey(id)))
        {
            // WHY: A verified recovery can release a permit whose return failed here. Its absence proves that only
            // if the return had failed before the read; a later permit may be newer than this state.
            _unreturned.TryRemove(id, out _);
        }

        return new ScimAdmissionSnapshot(
            state.Policy.Capacity,
            state.Active.Values.Count(permit => permit.Use == ScimAdmissionUse.Request),
            state.Active.Values.Count(permit => permit.Use == ScimAdmissionUse.Worker),
            state.Active.Values.Count(permit => permit.Use == ScimAdmissionUse.SerialReservation),
            state.Pending.Count)
        {
            Scope = ScimAdmissionScope.Installation,
            Queue = ScimAdmissionQueuePolicy.From(state.Policy),
            OldestWait = oldestWait,
            Unreturned = state.Active.Keys.Count(_unreturned.ContainsKey),
        };
    }

    private TimeSpan? OldestWait(
        Ledger state
    ) => state
        .Pending
        .Select(waiter => (TimeSpan?)Waited(state, waiter))
        .Max();

    private TimeSpan Waited(
        Ledger state,
        Waiter waiter
    )
    {
        if (waiter.Owner == _owner)
        {
            return waiter.Wait - (waiter.Deadline - SteadyNow());
        }

        // WHY: The time up to the mark is a duration of the waiter's own host; the time since is measured here.
        return _watched.TryGetValue(waiter.Id, out var watch)
            ? WaitedBefore(waiter, watch.Left) + _clock.GetElapsedTime(watch.Seen)
            : WaitedBefore(waiter, LeftAtMark(state, waiter));
    }

    private static TimeSpan WaitedBefore(
        Waiter waiter,
        TimeSpan left
    ) => left < waiter.Wait
        ? waiter.Wait - left
        : TimeSpan.Zero;
}
