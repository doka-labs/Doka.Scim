namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimSetStore<TContext>
{
    /// <summary>
    /// The most items one unit numbers, which bounds its memory and the time it holds the order row of the feed.
    /// </summary>
    internal const int SequenceBatch = 500;

    /// <summary>
    /// Gives the first committed publications of an outgoing feed that have no dispatch order yet the next orders of
    /// the feed.
    /// </summary>
    /// <returns>True when the batch was full, so further items may wait for an order.</returns>
    /// <remarks>
    /// Publishers do not number their items, so a publisher never waits for or fails because of another publisher of
    /// the feed. A unit that reads the feed order numbers the committed items first, under the order row of the feed:
    /// by publication time, then the stage of the publishing process, then the key. A later revision of a resource
    /// commits after the earlier one, and the revisions of one resource keep their revision order among the positions
    /// they take, also when the earlier revision lies beyond the batch.
    /// The order row is locked before the first ordinary read of the unit, so the unit numbers after the preceding
    /// numbering committed and only items that committed before it starts.
    /// </remarks>
    internal static async Task<bool> SequenceAsync(
        TContext db,
        string feed,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        await LockFeedOrderAsync(db, feed, cancellationToken)
            .ConfigureAwait(false);

        // WHY: The index on feed and dispatch order selects the items without an order. The event itself is not read:
        // a backlog of large events would otherwise be loaded only to be numbered.
        var waiting = db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Feed == feed && row.DispatchOrder == null);

        var pending = await waiting
            .OrderBy(row => row.Created)
            .ThenBy(row => row.Stage)
            .ThenBy(row => row.Key)
            .Take(maximum)
            .Select(row => new SequenceItem(
                row.Key,
                row.Created,
                row.Stage,
                row.ResourceType,
                row.Subject,
                row.Revision))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (pending.Count == 0)
        {
            return false;
        }

        var full = pending.Count == maximum;
        var earlier = full
            ? await EarlierRevisionsAsync(waiting, pending, cancellationToken)
                .ConfigureAwait(false)
            : [];

        var head = await db
                .Set<ScimSetDelivery>()
                .Where(row => row.Feed == feed && row.DispatchOrder != null)
                .MaxAsync(row => row.DispatchOrder, cancellationToken)
                .ConfigureAwait(false)
            ?? 0;

        // WHY: The unit reads the feed order right after numbering, so each order is written at once instead of with
        // the save at the end of the unit; a tracked instance of the item takes the stored order as unchanged value.
        var ordered = InRevisionOrder(pending, earlier);
        for (var index = 0; index < ordered.Length; index++)
        {
            var key = ordered[index].Key;
            var order = checked(head + index + 1);
            await db
                .Set<ScimSetDelivery>()
                .Where(row => row.Key == key && row.DispatchOrder == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.DispatchOrder, order), cancellationToken)
                .ConfigureAwait(false);

            if (db
                    .Set<ScimSetDelivery>()
                    .Local
                    .FindEntry(key) is { } tracked)
            {
                var property = tracked.Property(row => row.DispatchOrder);
                property.OriginalValue = order;
                property.CurrentValue = order;
                property.IsModified = false;
            }
        }

        return full;
    }

    /// <summary>
    /// Reads the waiting items beyond the batch that carry an earlier revision than an item of their resource inside
    /// it. Host clocks that disagree can give a later revision the earlier publication time.
    /// </summary>
    private static async Task<List<SequenceItem>> EarlierRevisionsAsync(
        IQueryable<ScimSetDelivery> waiting,
        List<SequenceItem> batch,
        CancellationToken cancellationToken
    )
    {
        var last = batch[^1].Created;
        var candidates = await waiting
            .Where(row => row.Created >= last
                && row.Revision != null
                && row.Subject != null
                && waiting.Any(later => later.Created <= last
                    && later.ResourceType == row.ResourceType
                    && later.Subject == row.Subject
                    && later.Revision > row.Revision))
            .Select(row => new SequenceItem(
                row.Key,
                row.Created,
                row.Stage,
                row.ResourceType,
                row.Subject,
                row.Revision))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var included = batch
            .Select(item => item.Key)
            .ToHashSet(StringComparer.Ordinal);

        return candidates
            .Where(item => !included.Contains(item.Key))
            .ToList();
    }

    /// <summary>Locks the order row of an outgoing feed on an engine with locking reads.</summary>
    private static Task LockFeedOrderAsync(
        TContext db,
        string feed,
        CancellationToken cancellationToken
    ) => ScimCoordinationLock.LockAsync(
        db,
        [ScimIdentityReservation.KeyFor("SET", "feed-order", feed)],
        cancellationToken);

    /// <summary>
    /// Keeps the positions of the time order and gives the items of one resource their positions in revision order.
    /// An earlier revision from beyond the batch takes the position of a later one, which waits for the next batch.
    /// </summary>
    private static SequenceItem[] InRevisionOrder(
        List<SequenceItem> pending,
        List<SequenceItem> earlier
    )
    {
        var ordered = pending.ToArray();
        var beyond = earlier.ToLookup(item => (item.ResourceType, item.Subject));
        var resources = pending
            .Select((item, position) => (Item: item, Position: position))
            .Where(entry => entry.Item.Revision is not null && entry.Item.Subject is not null)
            .GroupBy(entry => (entry.Item.ResourceType, entry.Item.Subject))
            .Where(group => group.Count() > 1 || beyond.Contains(group.Key))
            .ToArray();

        foreach (var resource in resources)
        {
            var positions = resource
                .Select(entry => entry.Position)
                .ToArray();

            var items = resource
                .Select(entry => entry.Item)
                .Concat(beyond[resource.Key])
                .OrderBy(item => item.Revision)
                .ThenBy(item => item.Stage)
                .ToArray();

            for (var index = 0; index < positions.Length; index++)
            {
                ordered[positions[index]] = items[index];
            }
        }

        return ordered;
    }

    /// <summary>What the numbering needs of an item.</summary>
    private sealed record SequenceItem(
        string Key,
        long Created,
        long Stage,
        string? ResourceType,
        string? Subject,
        long? Revision
    );
}
