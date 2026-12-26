using System.Data;

namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Refuses a database server that does not match the configuration of the context.</summary>
internal sealed class ScimServerCheckInterceptor : DbConnectionInterceptor, IDbCommandInterceptor
{
    private static readonly ConditionalWeakTable<DbConnection, object> s_checked = new();

    // WHY: EF reports no opening for a connection the host has opened itself, so the first command checks that one.
    public DbCommand CommandInitialized(
        CommandEndEventData eventData,
        DbCommand result
    )
    {
        if (result.Connection is { State: ConnectionState.Open } connection
            && !s_checked.TryGetValue(connection, out _)
            && Describe(eventData.Context, connection) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        return result;
    }

    public override void ConnectionOpened(
        DbConnection connection,
        ConnectionEndEventData eventData
    )
    {
        if (Describe(eventData.Context, connection) is not { } reason)
        {
            return;
        }

        connection.Close();

        throw new InvalidOperationException(reason);
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        if (Describe(eventData.Context, connection) is not { } reason)
        {
            return;
        }

        await connection
            .CloseAsync()
            .ConfigureAwait(false);

        throw new InvalidOperationException(reason);
    }

    private static string? Describe(
        DbContext? context,
        DbConnection connection
    )
    {
        var options = context?.GetService<IDbContextOptions>();
        var reason = options
            ?.FindExtension<ScimEngineOptions>()
            ?.ServerCheck
            ?.Invoke(options, connection);

        if (reason is null)
        {
            s_checked.TryAdd(connection, s_checked);
        }

        return reason;
    }
}
