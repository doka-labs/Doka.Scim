namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Counts stored rows whose lifetime ended, for the retention status of a store.</summary>
internal static class ScimDueRows
{
    /// <summary>Counts the rows and names when the oldest of them became due.</summary>
    /// <param name="times">The times at which the lifetimes of the due rows started.</param>
    /// <param name="lifetime">The lifetime that ended.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    internal static async Task<(int Count, DateTimeOffset? Oldest)> ReadAsync(
        IQueryable<long?> times,
        TimeSpan lifetime,
        CancellationToken cancellationToken
    )
    {
        var count = await times
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        if (count == 0)
        {
            return (0, null);
        }

        var oldest = await times
            .MinAsync(cancellationToken)
            .ConfigureAwait(false);

        return (count, oldest is { } ticks
            ? new DateTimeOffset(ticks, TimeSpan.Zero) + lifetime
            : null);
    }
}
