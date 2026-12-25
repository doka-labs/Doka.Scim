namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reports operational failures of a delivery pass that do not end the pass. The events name identifiers
/// only, never released values or exception texts.</summary>
internal static partial class ScimDeliveryLog
{
    [LoggerMessage(
        1120,
        LogLevel.Warning,
        "The incident sink did not accept notice {NoticeId} revision {Revision} of incident {IncidentId} for message "
        + "{MessageId} of target {Target} mapping {Mapping}. The notice stays open and is repeated.")]
    private static partial void NoticeRefused(
        ILogger logger,
        string noticeId,
        long revision,
        string incidentId,
        string messageId,
        string target,
        string mapping
    );

    [LoggerMessage(
        1121,
        LogLevel.Error,
        "The delivery cleanup of {Part} for target {Target} mapping {Mapping} failed with {ErrorType}. Deliveries "
        + "continue and the due rows stay in the cleanup backlog.")]
    private static partial void CleanupFailed(
        ILogger logger,
        string part,
        string target,
        string mapping,
        string errorType
    );

    internal static void NoticeRefused(
        DbContext context,
        ScimIncidentNotice notice
    ) => NoticeRefused(
        Logger(context),
        notice.NoticeId,
        notice.Revision,
        notice.IncidentId,
        notice.Affected.MessageId,
        notice.Affected.Target,
        notice.Affected.Mapping);

    internal static void CleanupFailed(
        DbContext context,
        ScimDeliveryRoute route,
        string part,
        string errorType
    ) => CleanupFailed(Logger(context), part, route.Target, route.Mapping, errorType);

    private static ILogger Logger(
        DbContext context
    ) => context
        .GetService<ILoggerFactory>()
        .CreateLogger("Doka.Scim.Delivery");
}
