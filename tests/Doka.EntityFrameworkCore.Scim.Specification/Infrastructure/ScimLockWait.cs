namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Reports when the work of a race either waits on a lock in the test database or has finished.
/// </summary>
/// <remarks>
/// A party whose blocking statement is also its decision in the unprotected case cannot be recognized by its
/// commands: the statement starts the same way whether it will wait or not. Every engine with row locks lists its
/// waiting sessions, which turns the wait into an observable state. Each test case owns its database, so counting the
/// waiters of that database keeps parallel tests on the same server apart and also covers a party behind HTTP.
/// The held party keeps its transaction open without running a statement. SQL Server and PostgreSQL also list short
/// waits of their own background work, so there only a wait behind such an idle transaction counts.
/// </remarks>
internal static class ScimLockWait
{
    // WHY: InnoDB serves INNODB_TRX from a cache that refreshes only when its last read lies more than 100 ms back;
    // reading more often keeps returning the state from before the wait.
    private static readonly TimeSpan s_cacheRefresh = TimeSpan.FromMilliseconds(150);

    /// <summary>Completes when a session of the test database waits on a lock or the work has finished.</summary>
    /// <param name="observer">A context of the test database outside the race that reads the lock state.</param>
    /// <param name="work">The work of the party that may wait.</param>
    /// <param name="cancellationToken">Ends the observation with the test.</param>
    /// <remarks>
    /// SQLite has one writer per database and its waiters wait inside the provider, so there is nothing to observe;
    /// the method returns at once and the engine orders the party behind the first unit anyway.
    /// </remarks>
    internal static async Task BlockedOrDoneAsync(
        DbContext observer,
        Task work,
        CancellationToken cancellationToken
    )
    {
        if (observer.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            return;
        }

        while (!work.IsCompleted)
        {
            if (await WaitersAsync(observer, cancellationToken) > 0)
            {
                return;
            }

            // WHY: No engine offers a notification for a lock wait; the loop reads the state again once the InnoDB
            // cache can refresh and ends on the state itself, not on elapsed time.
            await Task.WhenAny(work, Task.Delay(s_cacheRefresh, cancellationToken));
        }
    }

    private static async Task<int> WaitersAsync(
        DbContext observer,
        CancellationToken cancellationToken
    ) => await (observer.Database.ProviderName switch
    {
        "Doka.EntityFrameworkCore.MySql" when await IsMariaDbAsync(observer, cancellationToken) => observer.Database
            .SqlQuery<int>(
                $"""
                SELECT COUNT(*) AS `Value`
                FROM information_schema.INNODB_TRX AS t
                INNER JOIN information_schema.PROCESSLIST AS p ON p.ID = t.trx_mysql_thread_id
                WHERE t.trx_state = 'LOCK WAIT' AND p.DB = DATABASE()
                """),

        // WHY: MySQL 9 builds INNODB_TRX with the statement text of every transaction and fails on a statement
        // whose binary parameters have no utf8mb3 form. The lock wait tables carry no statement text.
        "Doka.EntityFrameworkCore.MySql" => observer.Database.SqlQuery<int>(
            $"""
            SELECT COUNT(DISTINCT w.REQUESTING_ENGINE_TRANSACTION_ID) AS `Value`
            FROM performance_schema.data_lock_waits AS w
            INNER JOIN performance_schema.data_locks AS l ON l.ENGINE_LOCK_ID = w.REQUESTING_ENGINE_LOCK_ID
            WHERE l.OBJECT_SCHEMA = DATABASE()
            """),
        "Npgsql.EntityFrameworkCore.PostgreSQL" => observer.Database.SqlQuery<int>(
            $"""
            SELECT CAST(COUNT(*) AS integer) AS "Value"
            FROM pg_stat_activity AS w
            WHERE w.datname = current_database() AND w.wait_event_type = 'Lock' AND EXISTS (
                SELECT 1
                FROM pg_stat_activity AS b
                WHERE b.pid = ANY(pg_blocking_pids(w.pid)) AND b.state = 'idle in transaction')
            """),

        // WHY: SQL Server also names a blocking session, -5, while a request waits for its own input or output. Only
        // the wait type tells a lock from a slow disk, as the documentation of sys.dm_exec_requests explains.
        "Microsoft.EntityFrameworkCore.SqlServer" => observer.Database.SqlQuery<int>(
            $"""
            SELECT COUNT(*) AS [Value]
            FROM sys.dm_exec_requests AS w
            INNER JOIN sys.dm_exec_sessions AS b ON b.session_id = w.blocking_session_id
            WHERE w.database_id = DB_ID() AND w.wait_type LIKE 'LCK[_]%'
                AND b.is_user_process = 1 AND b.status = 'sleeping' AND b.open_transaction_count > 0
            """),
        _ => throw new InvalidOperationException("The engine of the test database lists no lock waits."),
    }).SingleAsync(cancellationToken);

    private static Task<bool> IsMariaDbAsync(
        DbContext observer,
        CancellationToken cancellationToken
    ) => observer
        .Database
        .SqlQuery<bool>($"SELECT VERSION() LIKE '%MariaDB%' AS `Value`")
        .SingleAsync(cancellationToken);
}
