namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Makes every committed use of a PUT omission rule traceable without logging attribute values.</summary>
internal static partial class ScimPutRuleLog
{
    [LoggerMessage(
        1647,
        LogLevel.Information,
        "A replacement of {ResourceType} {ResourceId} in tenant {Tenant} source {Source} by actor {Actor} applied PUT "
        + "omission rules of generation {Generation} to [{Attributes}].")]
    private static partial void Applied(
        ILogger logger,
        string resourceType,
        string resourceId,
        string tenant,
        string source,
        string actor,
        string generation,
        string attributes
    );

    internal static void Applied(
        DbContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        string generation,
        IEnumerable<string> attributes
    ) => Applied(
        context
            .GetService<ILoggerFactory>()
            .CreateLogger("Doka.Scim.Provisioning"),
        type.Name,
        id,
        scope.TenantId,
        scope.SourceId,
        scope.ActorId,
        generation,
        string.Join(',', attributes));
}
