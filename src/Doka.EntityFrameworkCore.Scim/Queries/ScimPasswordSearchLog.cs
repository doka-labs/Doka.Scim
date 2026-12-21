namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimPasswordSearchLog
{
    internal static void Denied(
        DbContext context,
        ScimProvisioningScope scope,
        int occurrences
    )
    {
        var logger = context
            .GetService<ILoggerFactory>()
            .CreateLogger("Doka.Scim.Credentials");

        LocalDenied(logger, scope.TenantId, scope.SourceId, scope.ActorId, occurrences);
    }

    [LoggerMessage(
        EventId = 1646,
        EventName = "LocalPasswordFilterDenied",
        Level = LogLevel.Information,
        Message = "Local password filter denied tenant {Tenant} source {Source} actor {Actor} "
            + "occurrences {Occurrences}.")]
    private static partial void LocalDenied(
        ILogger logger,
        string tenant,
        string source,
        string actor,
        int occurrences
    );
}
