namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Removes bounded batches of account rows inside an owned write transaction.</summary>
internal static class ScimAccountDataRemoval
{
    /// <summary>Removes at most the specified number of the selected rows and returns their number.</summary>
    internal static async Task<int> RemoveAsync<TEntity>(
        DbContext db,
        ScimCreateSession session,
        IQueryable<TEntity> rows,
        int maximumRows,
        CancellationToken cancellationToken
    )
        where TEntity : class, IScimAccountState
    {
        if (maximumRows <= 0)
        {
            return 0;
        }

        var due = await rows
            .AsTracking()
            .Take(maximumRows)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in due)
        {
            session.Approve(db.Remove(row));
        }

        return due.Count;
    }
}
