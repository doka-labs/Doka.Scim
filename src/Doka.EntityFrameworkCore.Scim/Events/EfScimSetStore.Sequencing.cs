namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimSetStore<TContext>
{
    /// <summary>
    /// Gives the committed publications of an outgoing feed that have no dispatch order yet the next orders of the
    /// feed.
    /// </summary>
    /// <remarks>
    /// Publishers do not number their items, so a publisher never waits for or fails because of another publisher of
    /// the feed. A unit that reads the feed order numbers the committed items first, under the order row of the feed:
    /// by publication time, then the stage of the publishing process, then the key. A later revision of a resource
    /// commits after the earlier one, and the revisions of one resource keep their revision order among the positions
    /// they take.
    /// The order row is locked before the first ordinary read of the unit, so the unit numbers after the preceding
    /// numbering committed and only items that committed before it starts.
    /// </remarks>
    internal static async Task SequenceAsync(
        TContext db,
        string feed,
        CancellationToken cancellationToken
    )
    {
        await LockFeedOrderAsync(db, feed, cancellationToken)
            .ConfigureAwait(false);

        var pending = await db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Feed == feed && row.DispatchOrder == null)
            .OrderBy(row => row.Created)
            .ThenBy(row => row.Stage)
            .ThenBy(row => row.Key)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (pending.Count == 0)
        {
            return;
        }

        var head = await db
                .Set<ScimSetDelivery>()
                .Where(row => row.Feed == feed && row.DispatchOrder != null)
                .MaxAsync(row => row.DispatchOrder, cancellationToken)
                .ConfigureAwait(false)
            ?? 0;

        // WHY: The unit reads the feed order right after numbering, so each order is written at once instead of with
        // the save at the end of the unit; a tracked instance of the item takes the stored order as unchanged value.
        var ordered = InRevisionOrder(pending);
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
    /// </summary>
    private static ScimSetDelivery[] InRevisionOrder(
        List<ScimSetDelivery> pending
    )
    {
        var ordered = pending.ToArray();
        var resources = pending
            .Select((row, position) => (Row: row, Position: position))
            .Where(item => item.Row.Revision is not null && item.Row.Subject is not null)
            .GroupBy(item => (item.Row.ResourceType, item.Row.Subject))
            .Where(group => group.Count() > 1)
            .ToArray();

        foreach (var resource in resources)
        {
            var positions = resource
                .Select(item => item.Position)
                .ToArray();

            var rows = resource
                .Select(item => item.Row)
                .OrderBy(row => row.Revision)
                .ThenBy(row => row.Stage)
                .ToArray();

            for (var index = 0; index < positions.Length; index++)
            {
                ordered[positions[index]] = rows[index];
            }
        }

        return ordered;
    }
}
