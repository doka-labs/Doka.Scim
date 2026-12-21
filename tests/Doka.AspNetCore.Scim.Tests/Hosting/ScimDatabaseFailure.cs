using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Fails the chosen database command with a real provider exception once the test arms it.</summary>
internal sealed class ScimDatabaseFailure : DbCommandInterceptor
{
    private static readonly AsyncLocal<bool> s_request = new();
    private Func<DbCommand, int, bool>? _fails;
    private bool _requestsOnly;
    private int _seen;

    internal List<string> Commands { get; } = [];

    /// <summary>Whether the armed failure was raised; a test that expects it must check this.</summary>
    internal bool Fired { get; private set; }

    /// <summary>Starts counting commands; the predicate receives each command and its zero-based position.</summary>
    internal void Arm(
        Func<DbCommand, int, bool> fails,
        bool requestsOnly = false
    )
    {
        lock (Commands)
        {
            Commands.Clear();
            Fired = false;
            _seen = 0;
            _requestsOnly = requestsOnly;
            _fails = fails;
        }
    }

    /// <summary>Marks request processing so that commands of background workers can be told apart.</summary>
    internal static IStartupFilter RequestMarker() => new Marker();

    internal void Disarm()
    {
        lock (Commands)
        {
            _fails = null;
        }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result
    )
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result
    )
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result
    )
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default
    )
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    private void Inspect(
        DbCommand command
    )
    {
        lock (Commands)
        {
            if (_fails is not { } fails
                || (_requestsOnly && !s_request.Value))
            {
                return;
            }

            Commands.Add(command.CommandText);
            if (fails(command, _seen++))
            {
                _fails = null;
                Fired = true;
                throw new SqliteException("Injected database failure.", 10);
            }
        }
    }

    private sealed class Marker : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next
        ) => app =>
        {
            app.Use(async (http, following) =>
            {
                s_request.Value = true;
                await following(http);
            });

            next(app);
        };
    }
}
