using System.Data;

namespace Doka.EntityFrameworkCore.Scim.Sqlite;

/// <summary>
///     Installs the digest function the store queries call, because SQLite has no hash function of its own.
/// </summary>
internal sealed class SqliteScimDigestFunction : DbCommandInterceptor
{
    private static readonly ConditionalWeakTable<SqliteConnection, Lazy<bool>> s_connections = new();

    public override DbCommand CommandInitialized(
        CommandEndEventData eventData,
        DbCommand result
    )
    {
        // WHY: The host may open and share the connection itself, so the command is the first point EF reports for
        // every connection. The Lazy value subscribes once when several contexts reach a connection together.
        if (result.Connection is SqliteConnection connection)
        {
            _ = s_connections.GetValue(connection, static sqlite => new Lazy<bool>(() => Register(sqlite)))
                .Value;
        }

        return result;
    }

    private static bool Register(
        SqliteConnection connection
    )
    {
        // WHY: Microsoft.Data.Sqlite 10.0.16 restores functions without their deterministic flag on reopen.
        connection.StateChange += static (sender, state) =>
        {
            if (state.CurrentState == ConnectionState.Open
                && sender is SqliteConnection reopened)
            {
                Install(reopened);
            }
        };

        if (connection.State == ConnectionState.Open)
        {
            Install(connection);
        }

        return true;
    }

    private static void Install(
        SqliteConnection connection
    ) => connection.CreateFunction<string?, string?>(
        ScimRelationalHash.SqliteFunction,
        static value => value is null
            ? null
            : ScimRelationalHash.Sha256Ascii(value),
        true);
}
