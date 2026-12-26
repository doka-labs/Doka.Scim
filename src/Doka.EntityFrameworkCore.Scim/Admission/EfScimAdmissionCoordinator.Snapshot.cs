namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimAdmissionCoordinator<TContext>
{
    private readonly ConcurrentDictionary<Guid, byte> _unreturned = new();

    private ScimAdmissionSnapshot Describe(
        Ledger state
    )
    {
        // WHY: The ledger is a private copy, so the ended waiters leave only this reading and not the store.
        RemoveEnded(state, Guid.Empty, SteadyNow());
        foreach (var id in _unreturned.Keys.Where(id => !state.Active.ContainsKey(id)))
        {
            // WHY: A verified recovery can release a permit whose return failed here; only then is it settled.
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
            OldestWait = OldestWait(state),
            Unreturned = state.Active.Keys.Count(_unreturned.ContainsKey),
        };
    }

    private TimeSpan? OldestWait(
        Ledger state
    )
    {
        lock (_watchGate)
        {
            return state
                .Pending
                .Select(waiter => (TimeSpan?)Waited(state, waiter))
                .Max();
        }
    }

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
        var left = state.Marks.GetValueOrDefault(waiter.Owner) is { } mark
            ? waiter.Deadline - mark.At
            : waiter.Wait;

        var before = left < waiter.Wait
            ? waiter.Wait - left
            : TimeSpan.Zero;

        return _watched.TryGetValue(waiter.Id, out var watch)
            ? before + _clock.GetElapsedTime(watch.Seen)
            : before;
    }
}
