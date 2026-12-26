using System.IO;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>The SQLite database file of one test host, deleted when the host has ended.</summary>
/// <remarks>
/// Requests and background workers of a host run at the same time, and a <see cref="SqliteConnection" /> is not
/// thread-safe: two concurrent users of one open connection can corrupt its list of commands, and closing it later
/// fails with a <see cref="NullReferenceException" />. Every context of a host therefore opens a connection of its own
/// to this file; an in-memory database would exist only on one shared connection.
/// </remarks>
internal sealed class ScimSqliteFile : IAsyncDisposable
{
    private static readonly string[] s_suffixes = ["", "-wal", "-shm"];
    private readonly string _path;

    private ScimSqliteFile(
        string path
    )
    {
        _path = path;
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,

            // WHY: SQLite repeats a command against a locked file until this timeout, and the speed of the machine must
            // not decide a case; zero repeats without a limit.
            DefaultTimeout = 0,
        }.ToString();
    }

    /// <summary>Gets the connection string for the contexts of the host.</summary>
    internal string ConnectionString { get; }

    public async ValueTask DisposeAsync()
    {
        await using (var pooled = new SqliteConnection(ConnectionString))
        {
            SqliteConnection.ClearPool(pooled);
        }

        foreach (var suffix in s_suffixes)
        {
            File.Delete(_path + suffix);
        }
    }

    /// <summary>Creates an empty database whose readers do not block its writer.</summary>
    internal static async Task<ScimSqliteFile> CreateAsync(
        CancellationToken cancellationToken
    )
    {
        var file = new ScimSqliteFile(
            Path.Combine(Path.GetTempPath(), FormattableString.Invariant($"doka-scim-{Guid.NewGuid():N}.db")));

        await file.ExecuteAsync("PRAGMA journal_mode=WAL", cancellationToken);

        return file;
    }

    /// <summary>Opens a connection beside those of the host.</summary>
    internal async Task<SqliteConnection> OpenAsync(
        CancellationToken cancellationToken
    )
    {
        var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        return connection;
    }

    /// <summary>Runs a statement beside the host and returns the number of changed rows.</summary>
    internal async Task<int> ExecuteAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Replaces the content of another database with the content of this one.</summary>
    internal async Task CopyToAsync(
        ScimSqliteFile target,
        CancellationToken cancellationToken
    )
    {
        await using var source = await OpenAsync(cancellationToken);
        await using var destination = await target.OpenAsync(cancellationToken);
        source.BackupDatabase(destination);
    }
}
