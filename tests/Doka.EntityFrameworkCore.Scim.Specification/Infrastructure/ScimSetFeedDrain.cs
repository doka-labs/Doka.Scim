using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Reads every pending original of an outgoing feed as a poller does: a page, its acknowledgment, the next page,
///     until no original is left. Later events of a subject only follow once the earlier one is acknowledged.
/// </summary>
public static class ScimSetFeedDrain
{
    /// <summary>Delivers and acknowledges every pending original of the feed, in delivery order.</summary>
    public static async Task<IReadOnlyList<ScimSetItem>> DeliverAllAsync(
        IScimSetStore store,
        ScimSetFeed feed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        List<ScimSetItem> delivered = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (true)
        {
            var page = await store.DeliverAsync(feed, 50, IScimSetStore.DefaultMaximumBytes, cancellationToken);
            if (page.Items.Count == 0)
            {
                return delivered;
            }

            if (!page.Items.All(item => seen.Add(item.Id)))
            {
                throw new InvalidOperationException("An acknowledged original was delivered again.");
            }

            delivered.AddRange(page.Items);
            var acknowledgment = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    ack = page
                        .Items
                        .Select(item => item.Id)
                        .ToArray(),
                });

            await store.ConfirmAsync(feed, ScimSetPoll.Read(acknowledgment), cancellationToken);
        }
    }
}
