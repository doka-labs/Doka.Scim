namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Applies the locking reads of the engine to store queries.</summary>
internal static class ScimRowLocking
{
    /// <summary>
    /// Returns the query as a shared locking read on an engine that needs one, otherwise unchanged. Use it where a
    /// write decides on rows another write could change or insert before the commit.
    /// </summary>
    internal static IQueryable<TEntity> Shared<TEntity>(
        DbContext context,
        IQueryable<TEntity> query
    )
        where TEntity : class => Locks(context)
            ?.Shared(query)
        ?? query;

    /// <summary>
    /// Returns the query as an exclusive locking read on an engine that needs one, otherwise unchanged. Use it where a
    /// write reads rows it then changes, or counts rows against a limit.
    /// </summary>
    internal static IQueryable<TEntity> Exclusive<TEntity>(
        DbContext context,
        IQueryable<TEntity> query
    )
        where TEntity : class => Locks(context)
            ?.Exclusive(query)
        ?? query;

    /// <summary>
    ///     Reports whether the engine decides under repeatable read and needs locking reads and lock rows.
    /// </summary>
    internal static bool LocksRows(
        DbContext context
    ) => Locks(context) is not null;

    /// <summary>
    /// Returns the isolation of the transactions the store opens: repeatable read on an engine that supplies locking
    /// reads for the decisions that need them, otherwise serializable.
    /// </summary>
    /// <remarks>
    /// MariaDB and MySQL run serializable transactions by turning every read into a shared locking read, which also
    /// excludes the membership graph's write path. There the store locks exactly the rows its decisions depend on.
    /// </remarks>
    internal static DbIsolationLevel StoreIsolation(
        DbContext context
    ) => LocksRows(context)
        ? DbIsolationLevel.RepeatableRead
        : DbIsolationLevel.Serializable;

    private static IScimRowLocks? Locks(
        DbContext context
    ) => ((IInfrastructure<IServiceProvider>)context).Instance.GetService<IScimRowLocks>();
}
