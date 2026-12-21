using System.Collections.Concurrent;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// Keeps the cleaned databases of finished test cases for the next case of the same test class. Creating the SCIM
/// schema is DDL, which the server runs one statement after another; reusing a database whose tables the next case
/// creates again turns that work into deleting rows.
/// </summary>
internal static class MySqlDatabasePool
{
    private static readonly ConcurrentDictionary<string, ConcurrentBag<PooledSchema>> s_idle = new(
        StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, MySqlDatabaseLease> s_leases = new(StringComparer.Ordinal);

    /// <summary>Gets the key the pool keeps databases under: the test class of the running case.</summary>
    internal static string Key => TestContext.Current.TestClass?.TestClassName ?? string.Empty;

    // WHY: Only MariaDB names the table in CHECK_CONSTRAINTS. MySQL check names are unique per schema, so its table
    // comes from TABLE_CONSTRAINTS by name.
    // https://mariadb.com/kb/en/information-schema-check_constraints-table/
    // https://dev.mysql.com/doc/refman/8.4/en/information-schema-check-constraints-table.html
    // https://dev.mysql.com/doc/refman/8.4/en/create-table-check-constraints.html
    private static string CheckConstraints => MySqlServer.IsMariaDb
        ? "information_schema.CHECK_CONSTRAINTS"
        : """
        (SELECT t.TABLE_NAME, c.CONSTRAINT_SCHEMA, c.CONSTRAINT_NAME, c.CHECK_CLAUSE
            FROM information_schema.CHECK_CONSTRAINTS AS c
            JOIN information_schema.TABLE_CONSTRAINTS AS t ON t.CONSTRAINT_SCHEMA = c.CONSTRAINT_SCHEMA
                AND t.CONSTRAINT_NAME = c.CONSTRAINT_NAME AND t.CONSTRAINT_TYPE = 'CHECK') AS checks
        """;

    /// <summary>Takes an idle database of the test class, or returns null.</summary>
    internal static PooledSchema? Take(
        string key
    ) => s_idle.TryGetValue(key, out var idle) && idle.TryTake(out var schema)
        ? schema
        : null;

    /// <summary>Registers the lease of a database for the creator that serves its contexts.</summary>
    internal static void Open(
        MySqlDatabaseLease lease
    ) => s_leases[lease.Name] = lease;

    /// <summary>Gets the lease of a database, or null for a database outside the pool.</summary>
    internal static MySqlDatabaseLease? Find(
        string database
    ) => s_leases.GetValueOrDefault(database);

    /// <summary>
    /// Ends a lease: keeps the database for the next case of the test class when its structure is the one its
    /// creator recorded and every table is empty after the rows are deleted, and reports false otherwise.
    /// </summary>
    internal static async Task<bool> CloseAsync(
        MySqlDatabaseLease lease,
        string key
    )
    {
        s_leases.TryRemove(lease.Name, out _);
        await using var connection = new MySqlConnection(lease.AdminConnection);
        await connection.OpenAsync(CancellationToken.None);
        if (await FingerprintAsync(connection, lease.Name) != lease.Fingerprint)
        {
            return false;
        }

        var tables = lease
            .Tables
            .Values
            .SelectMany(names => names)
            .ToArray();

        if (tables.Length != 0)
        {
            await ExecuteAsync(
                connection,
                "SET FOREIGN_KEY_CHECKS = 0; "
                + string.Concat(tables.Select(table => $"DELETE FROM {Quote(lease.Name)}.{Quote(table)}; "))
                + "SET FOREIGN_KEY_CHECKS = 1;");

            await using var check = connection.CreateCommand();
            check.CommandText = "SELECT "
                + string.Join(
                    " + ",
                    tables.Select(table => $"EXISTS (SELECT 1 FROM {Quote(lease.Name)}.{Quote(table)})"));

            if (Convert.ToInt64(await check.ExecuteScalarAsync(CancellationToken.None), CultureInfo.InvariantCulture)
                != 0)
            {
                return false;
            }
        }

        s_idle
            .GetOrAdd(key, _ => [])
            .Add(new PooledSchema(lease.Name, lease.Tables, lease.Fingerprint));

        return true;
    }

    /// <summary>
    /// Ends every server session on the database, as closing the unpooled connections of a case did before the pool
    /// existed.
    /// </summary>
    /// <remarks>
    /// A pooled connection keeps its server session after the case returns it, and with it a transaction an aborted
    /// operation left open, until the driver reuses the connection.
    /// </remarks>
    internal static async Task EndSessionsAsync(
        MySqlDatabaseLease lease
    )
    {
        await using var connection = new MySqlConnection(lease.AdminConnection);
        await connection.OpenAsync(CancellationToken.None);
        var sessions = new List<long>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
            SELECT ID FROM information_schema.PROCESSLIST WHERE DB = @db AND ID <> CONNECTION_ID()
            """;

            command.Parameters.AddWithValue("@db", lease.Name);
            await using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
            while (await reader.ReadAsync(CancellationToken.None))
            {
                sessions.Add(Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture));
            }
        }

        foreach (var session in sessions)
        {
            try
            {
                await ExecuteAsync(connection, "KILL " + session.ToString(CultureInfo.InvariantCulture));
            }
            catch (MySqlException error) when (error.ErrorCode == MySqlErrorCode.NoSuchThread)
            {
                // WHY: The session ended between the listing and the kill, which is the state this method wants.
            }
        }
    }

    /// <summary>
    /// Returns a digest of everything a case can add to a database: tables, columns, indexes, foreign keys and
    /// check constraints, and the number of triggers, views, routines and events.
    /// </summary>
    internal static async Task<string> FingerprintAsync(
        MySqlConnection connection,
        string database
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SET SESSION group_concat_max_len = 1073741824;
            SELECT CONCAT_WS('#',
                (SELECT SHA2(GROUP_CONCAT(CONCAT_WS(':', TABLE_NAME, TABLE_TYPE)
                    ORDER BY TABLE_NAME SEPARATOR '|'), 256)
                    FROM information_schema.TABLES WHERE TABLE_SCHEMA = @db),
                (SELECT SHA2(GROUP_CONCAT(CONCAT_WS(':', TABLE_NAME, COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE,
                    IFNULL(COLUMN_DEFAULT, '~'), EXTRA, IFNULL(COLLATION_NAME, ''))
                    ORDER BY TABLE_NAME, ORDINAL_POSITION SEPARATOR '|'), 256)
                    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @db),
                (SELECT SHA2(GROUP_CONCAT(CONCAT_WS(':', TABLE_NAME, INDEX_NAME, NON_UNIQUE, SEQ_IN_INDEX,
                    COLUMN_NAME) ORDER BY TABLE_NAME, INDEX_NAME, SEQ_IN_INDEX SEPARATOR '|'), 256)
                    FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = @db),
                (SELECT SHA2(GROUP_CONCAT(CONCAT_WS(':', TABLE_NAME, CONSTRAINT_NAME, COLUMN_NAME,
                    IFNULL(REFERENCED_TABLE_NAME, ''), IFNULL(REFERENCED_COLUMN_NAME, ''))
                    ORDER BY TABLE_NAME, CONSTRAINT_NAME, ORDINAL_POSITION SEPARATOR '|'), 256)
                    FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA = @db),
                (SELECT SHA2(GROUP_CONCAT(CONCAT_WS(':', TABLE_NAME, CONSTRAINT_NAME, CHECK_CLAUSE)
                    ORDER BY TABLE_NAME, CONSTRAINT_NAME SEPARATOR '|'), 256)
                    FROM {CheckConstraints} WHERE CONSTRAINT_SCHEMA = @db),
                (SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = @db),
                (SELECT COUNT(*) FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA = @db),
                (SELECT COUNT(*) FROM information_schema.EVENTS WHERE EVENT_SCHEMA = @db))
            """;

        command.Parameters.AddWithValue("@db", database);

        return Convert.ToString(await command.ExecuteScalarAsync(CancellationToken.None), CultureInfo.InvariantCulture)
            ?? string.Empty;
    }

    /// <summary>Lists the base tables of a database.</summary>
    internal static async Task<HashSet<string>> TablesAsync(
        MySqlConnection connection,
        string database
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = @db";
        command.Parameters.AddWithValue("@db", database);
        var tables = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
        while (await reader.ReadAsync(CancellationToken.None))
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    internal static async Task ExecuteAsync(
        MySqlConnection connection,
        string sql
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    internal static string Quote(
        string name
    ) => "`" + name.Replace("`", "``", StringComparison.Ordinal) + "`";
}

/// <summary>An idle, empty database of the pool with the tables of each schema signature its cases created.</summary>
internal sealed record PooledSchema(
    string Name,
    Dictionary<string, string[]> Tables,
    string Fingerprint
);

/// <summary>
/// The state of one database while a case uses it: the tables of each schema signature, the signatures the case
/// requested and the structure the creator recorded last.
/// </summary>
internal sealed class MySqlDatabaseLease
{
    internal MySqlDatabaseLease(
        string name,
        string adminConnection,
        PooledSchema? inherited
    )
    {
        Name = name;
        AdminConnection = adminConnection;
        Tables = inherited is null
            ? new Dictionary<string, string[]>(StringComparer.Ordinal)
            : new Dictionary<string, string[]>(inherited.Tables, StringComparer.Ordinal);

        Fingerprint = inherited?.Fingerprint ?? string.Empty;
    }

    internal string Name { get; }

    internal string AdminConnection { get; }

    internal Dictionary<string, string[]> Tables { get; }

    internal HashSet<string> Used { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets whether a context of the case has created or claimed tables.</summary>
    internal bool Touched { get; set; }

    internal string Fingerprint { get; set; }

    /// <summary>Serializes the schema work of the contexts of one case, which can run on parallel tasks.</summary>
    internal SemaphoreSlim Gate { get; } = new(1, 1);
}
