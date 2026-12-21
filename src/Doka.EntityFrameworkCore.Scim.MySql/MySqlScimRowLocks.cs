namespace Doka.EntityFrameworkCore.Scim.MySql;

/// <summary>Locking reads of MariaDB and MySQL through the native provider.</summary>
/// <remarks>
/// The store runs on these engines under repeatable read, where an ordinary read sees a snapshot and takes no lock.
/// The provider emits the shared lock as FOR SHARE on MySQL and LOCK IN SHARE MODE on MariaDB and rejects query shapes
/// it cannot lock before the command runs.
/// </remarks>
internal sealed class MySqlScimRowLocks : IScimRowLocks
{
    public IQueryable<TEntity> Shared<TEntity>(
        IQueryable<TEntity> query
    )
        where TEntity : class => query.ForShare();

    public IQueryable<TEntity> Exclusive<TEntity>(
        IQueryable<TEntity> query
    )
        where TEntity : class => query.ForUpdate();
}
