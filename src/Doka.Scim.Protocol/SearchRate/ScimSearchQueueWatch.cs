namespace Doka.Scim.Protocol.Search;

/// <summary>Judges on one host when the waiting positions of a shared search queue have ended.</summary>
/// <remarks>
///     WHY: The clocks of two hosts are not comparable, so a stored deadline of another host says nothing here. A
///     position ends once this host has itself seen it for its whole wait. A running host removes its own positions
///     on time; only a position whose host stopped stays that long.
/// </remarks>
internal sealed class ScimSearchQueueWatch
{
    // WHY: The storage is one object for the lifetime of its host, so the hosts of one process keep apart and a
    // storage that is gone takes its watch with it.
    private static readonly ConditionalWeakTable<IScimSearchRateStorage, ScimSearchQueueWatch> s_watches = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Dictionary<Guid, long>> _seen = new(StringComparer.Ordinal);

    /// <summary>Gets the watch of the host that uses the storage.</summary>
    internal static ScimSearchQueueWatch For(
        IScimSearchRateStorage storage
    ) => s_watches.GetValue(storage, _ => new ScimSearchQueueWatch());

    /// <summary>Records that a position entered the queue on this host at the given timestamp.</summary>
    internal void Entered(
        string queue,
        Guid id,
        long timestamp
    )
    {
        lock (_gate)
        {
            if (!_seen.TryGetValue(queue, out var seen))
            {
                _seen[queue] = seen = [];
            }

            seen[id] = timestamp;
        }
    }

    /// <summary>Removes the positions whose wait has ended by the monotonic clock of this host.</summary>
    internal void RemoveEnded(
        string queue,
        List<ScimSearchRateTicket> tickets,
        TimeProvider clock,
        long timestamp
    )
    {
        lock (_gate)
        {
            var known = _seen.GetValueOrDefault(queue);
            var seen = tickets.ToDictionary(
                ticket => ticket.Id,
                ticket => known is not null && known.TryGetValue(ticket.Id, out var first)
                    ? first
                    : timestamp);

            tickets.RemoveAll(ticket => clock.GetElapsedTime(seen[ticket.Id], timestamp)
                    .Ticks
                >= ticket.Wait);

            if (seen.Count == 0)
            {
                _seen.Remove(queue);
            }
            else
            {
                _seen[queue] = seen;
            }
        }
    }
}
