using System.Data;
using System.Diagnostics;
using Xunit.Sdk;
using Xunit.v3;

namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

/// <summary>
/// Reports while the run is going which requests of the server wait and whether new connections still open, so the
/// log of a stalled or cancelled run names what it waited for.
/// </summary>
/// <remarks>
/// A report names test databases, sessions, wait types and durations. It never carries the text of a statement, a
/// parameter or a connection string.
/// </remarks>
internal sealed class SqlServerStallWatch : IAsyncDisposable
{
    // WHY: The CI step that names the long-running tests finds the reports in the diagnostic log by this label.
    private const string Label = "[SQL Server Stall]";

    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(5);
    private readonly SqlConnection _connection;
    private readonly string _connectionString;
    private readonly IMessageSink _reports;
    private readonly CancellationTokenSource _stop = new();
    private Task _watching = Task.CompletedTask;

    private SqlServerStallWatch(
        string connectionString,
        IMessageSink reports
    )
    {
        _connectionString = connectionString;
        _connection = new SqlConnection(connectionString);
        _reports = reports;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _watching;
        await ReportRefusalsAsync();
        await _connection.DisposeAsync();
        _stop.Dispose();
    }

    /// <summary>Starts the watch on the master database of the server.</summary>
    internal static SqlServerStallWatch Start(
        string connectionString,
        IMessageSink reports
    )
    {
        var watch = new SqlServerStallWatch(connectionString, reports);

        // WHY: SqlClient limits only the asynchronous unpooled opens. The watch has to work while they are blocked,
        // so it opens its connection synchronously and keeps it.
        watch._connection.Open();
        watch._watching = Task.WhenAll(watch.WatchRequestsAsync(), watch.WatchOpensAsync());

        return watch;
    }

    /// <summary>
    /// Describes every request that has waited at least the given time, with the state of the session blocking it.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> ReadWaitsAsync(
        SqlConnection connection,
        TimeSpan minimum,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
        SELECT CONCAT(
            DB_NAME(r.database_id), ': session ', r.session_id, ' runs ', r.command, ' since ',
            r.total_elapsed_time, ' ms, waits ', r.wait_time, ' ms for ', COALESCE(r.wait_type, 'nothing'),
            CASE WHEN r.blocking_session_id = 0 THEN '' ELSE CONCAT(
                ', blocked by session ', r.blocking_session_id, ' (', b.status, ', ',
                b.open_transaction_count, ' open transactions, idle since ',
                CASE WHEN b.status = 'sleeping'
                    THEN DATEDIFF_BIG(millisecond, b.last_request_end_time, SYSDATETIME()) ELSE 0 END,
                ' ms)') END)
        FROM sys.dm_exec_requests AS r
        JOIN sys.dm_exec_sessions AS s ON s.session_id = r.session_id
        LEFT JOIN sys.dm_exec_sessions AS b ON b.session_id = r.blocking_session_id
        WHERE s.is_user_process = 1
            AND r.session_id <> @@SPID
            AND r.total_elapsed_time >= @minimum
        ORDER BY r.total_elapsed_time DESC
        """;

        command.Parameters.AddWithValue("@minimum", (int)minimum.TotalMilliseconds);
        var waits = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            waits.Add(reader.GetString(0));
        }

        return waits;
    }

    /// <summary>Reads when the server refused a login because its database no longer exists.</summary>
    internal static async Task<IReadOnlyList<DateTime>> ReadRefusedLoginsAsync(
        SqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "EXEC sys.sp_readerrorlog 0, 1, N'Failed to open the explicitly specified database'";
        var refusals = new List<DateTime>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            refusals.Add(reader.GetDateTime(0));
        }

        return refusals;
    }

    // WHY: The container is removed after this report, so a server that no longer answers must not end the cleanup.
    private async Task ReportRefusalsAsync()
    {
        if (_connection.State != ConnectionState.Open)
        {
            Report("The refused logins cannot be read: the connection of the watch is closed");
            return;
        }

        try
        {
            Report(DescribeRefusals(await ReadRefusedLoginsAsync(_connection, CancellationToken.None)));
        }
        catch (DbException error)
        {
            Report("The refused logins cannot be read: " + Describe(error));
        }
    }

    // WHY: A login to a dropped database comes from an open that a stopped case had already cancelled. As many of
    // them at once as the host has processors could block every open; the report shows whether that happens.
    private static string DescribeRefusals(
        IReadOnlyList<DateTime> refusals
    )
    {
        var most = refusals
            .Select(first => refusals.Count(other => other >= first && other < first.AddSeconds(10)))
            .DefaultIfEmpty()
            .Max();

        return FormattableString.Invariant($"{refusals.Count} logins asked for a dropped database, at most ")
            + FormattableString.Invariant($"{most} within 10 s on {Environment.ProcessorCount} processors");
    }

    private async Task WatchRequestsAsync()
    {
        using var timer = new PeriodicTimer(s_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                foreach (var wait in await ReadWaitsAsync(_connection, s_interval, _stop.Token))
                {
                    Report(wait);
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (DbException error) when (!_stop.IsCancellationRequested)
        {
            Report("The requests can no longer be read: " + Describe(error));
        }
        catch (DbException) when (_stop.IsCancellationRequested) { }
    }

    /// <summary>Opens a connection the way the cases do and reports an opening that takes long.</summary>
    private async Task WatchOpensAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(s_interval, _stop.Token);
                await using var connection = new SqlConnection(_connectionString);
                var started = Stopwatch.GetTimestamp();
                var opening = connection.OpenAsync(_stop.Token);
                while (await Task.WhenAny(opening, Task.Delay(s_interval, _stop.Token)) != opening)
                {
                    _stop.Token.ThrowIfCancellationRequested();
                    Report(Waited("A connection to master has not opened after", started));
                }

                try
                {
                    await opening;
                }
                catch (DbException error) when (!_stop.IsCancellationRequested)
                {
                    Report(Waited("A connection to master failed after", started) + ": " + Describe(error));
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (DbException) when (_stop.IsCancellationRequested) { }
    }

    private static string Waited(
        string text,
        long started
    ) => FormattableString.Invariant($"{text} {Stopwatch.GetElapsedTime(started).TotalSeconds:F0} s");

    // WHY: The message of a database error can quote names and values; its number and state identify it.
    private static string Describe(
        DbException error
    ) => error is SqlException sql
        ? FormattableString.Invariant($"SQL Server error {sql.Number}, state {sql.State}")
        : error.GetType()
            .Name;

    private void Report(
        string text
    ) => _reports.OnMessage(new DiagnosticMessage(Label + " " + text));
}
