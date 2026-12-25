using Microsoft.AspNetCore.Http;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Where the database stops answering a request.</summary>
public enum ScimStallPoint
{
    /// <summary>The connection does not open until the caller gives up.</summary>
    Connection,

    /// <summary>The command does not return until the caller gives up.</summary>
    Command,

    /// <summary>The provider ends the command with its own timeout, before the operation budget is exhausted.</summary>
    CommandTimeout,
}

/// <summary>
/// Lets the database stop answering the requests of one route, while the background workers of the host keep running.
/// </summary>
internal sealed class ScimRequestStall
{
    // WHY: The budget only has to be shorter than a stall that never ends by itself, so its length decides nothing;
    // for the timeout of the provider it must not end first.
    private static readonly TimeSpan s_short = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan s_beyondAnyRun = TimeSpan.FromDays(1);

    private readonly ScimStallPoint _point;
    private readonly AsyncLocal<bool> _request = new();
    private volatile string? _route;

    internal ScimRequestStall(
        ScimStallPoint point
    )
    {
        _point = point;
        Interceptors = [new Commands(this), new Connections(this)];
    }

    /// <summary>Gets the budgets of the host: short ones when the budget has to end the stall.</summary>
    internal ScimOperationBudgetOptions Budget => _point == ScimStallPoint.CommandTimeout
        ? new ScimOperationBudgetOptions
        {
            Read = s_beyondAnyRun,
            Write = s_beyondAnyRun,
        }
        : new ScimOperationBudgetOptions
        {
            Read = s_short,
            Write = s_short,
        };

    internal IInterceptor[] Interceptors { get; }

    /// <summary>Stalls requests whose path contains the segment until <see cref="End" />.</summary>
    internal void Begin(
        string segment
    ) => _route = segment;

    internal void End() => _route = null;

    /// <summary>Marks the database work of the stalled requests.</summary>
    internal Task ObserveAsync(
        HttpContext http,
        Func<Task> next
    )
    {
        _request.Value = _route is { } route
            && http.Request.Path.Value?.Contains(route, StringComparison.Ordinal) == true;

        return next();
    }

    private async Task StallAsync(
        ScimStallPoint point,
        CancellationToken cancellationToken
    )
    {
        if (!_request.Value)
        {
            return;
        }

        if (point == ScimStallPoint.Command
            && _point == ScimStallPoint.CommandTimeout)
        {
            throw new CommandTimeout();
        }

        if (point == _point)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private sealed class CommandTimeout : DbException
    {
        internal CommandTimeout() : base("The command timeout expired.") { }
    }

    private sealed class Commands : DbCommandInterceptor
    {
        private readonly ScimRequestStall _stall;

        internal Commands(
            ScimRequestStall stall
        )
        {
            _stall = stall;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            await _stall.StallAsync(ScimStallPoint.Command, cancellationToken);

            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            await _stall.StallAsync(ScimStallPoint.Command, cancellationToken);

            return result;
        }
    }

    private sealed class Connections : DbConnectionInterceptor
    {
        private readonly ScimRequestStall _stall;

        internal Connections(
            ScimRequestStall stall
        )
        {
            _stall = stall;
        }

        public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            await _stall.StallAsync(ScimStallPoint.Connection, cancellationToken);

            return result;
        }
    }
}
