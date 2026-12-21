namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext> : IScimDeliveryBacklogInspector
{
    /// <inheritdoc />
    public async Task<ScimDeliveryBacklog> ReadBacklogAsync(
        CancellationToken cancellationToken
    )
    {
        var counts = await Context
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .Where(row => row.Pipeline == _pipeline
                && (row.State == ScimDeliveryState.Pending
                    || row.State == ScimDeliveryState.Claimed
                    || row.State == ScimDeliveryState.Blocked
                    || row.State == ScimDeliveryState.Unknown))
            .GroupBy(row => row.Pipeline)
            .Select(group => new
            {
                Pending = group.LongCount(row => row.State == ScimDeliveryState.Pending),
                Claimed = group.LongCount(row => row.State == ScimDeliveryState.Claimed),
                Blocked = group.LongCount(row => row.State == ScimDeliveryState.Blocked),
                Unknown = group.LongCount(row => row.State == ScimDeliveryState.Unknown),
                Attempts = group.Sum(row => (long)row.Attempts),
                Oldest = group.Min(row => row.Created),
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (counts is null)
        {
            return new ScimDeliveryBacklog(0, 0, 0, 0, 0, null);
        }

        var age = TimeSpan.FromTicks(
            Math.Max(
                0,
                _clock.GetUtcNow()
                    .UtcTicks
                - counts.Oldest));

        return new ScimDeliveryBacklog(
            counts.Pending,
            counts.Claimed,
            counts.Blocked,
            counts.Unknown,
            counts.Attempts,
            age);
    }
}
