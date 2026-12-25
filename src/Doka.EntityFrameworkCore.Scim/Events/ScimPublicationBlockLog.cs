namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reports every committed change that a feed cannot receive, without logging attribute values.</summary>
internal static partial class ScimPublicationBlockLog
{
    [LoggerMessage(
        1109,
        LogLevel.Warning,
        "Feed {FeedId} cannot receive the change of transaction {Transaction} ({Reason}). The write is committed. The "
        + "blocked publication holds later events of the same resource until a correction releases it.")]
    private static partial void Blocked(
        ILogger logger,
        string feedId,
        string transaction,
        string reason
    );

    internal static void Blocked(
        DbContext context,
        string feedId,
        string transaction,
        string reason
    ) => Blocked(
        context
            .GetService<ILoggerFactory>()
            .CreateLogger("Doka.Scim.Events"),
        feedId,
        transaction,
        reason);
}
