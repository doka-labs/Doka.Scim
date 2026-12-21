namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
/// Turns a store query into a locking read on an engine whose isolation does not protect what a write reads.
/// </summary>
/// <remarks>
/// A locking read returns the latest committed rows and holds its lock until the transaction ends. The database
/// adapter that needs it registers an implementation through <c>UseScim()</c>; on the other engines the isolation of
/// the store already protects these reads, and the store leaves the query unchanged.
/// </remarks>
internal interface IScimRowLocks
{
    /// <summary>Returns the query as a read that shares its lock with other readers but excludes writers.</summary>
    IQueryable<TEntity> Shared<TEntity>(
        IQueryable<TEntity> query
    )
        where TEntity : class;

    /// <summary>Returns the query as a read that excludes other locking readers and writers.</summary>
    IQueryable<TEntity> Exclusive<TEntity>(
        IQueryable<TEntity> query
    )
        where TEntity : class;
}
