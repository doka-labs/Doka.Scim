namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Refuses a read grant that would return a resource without one of its required extensions.</summary>
internal static partial class ScimRequiredExtensions
{
    private const string UnavailableDetail = "The configured access to this resource type is unavailable.";

    /// <remarks>
    ///     WHY: RFC 7643 section 6 says a resource MUST include every extension its resource type marks as required.
    ///     A grant that reads the resource type but withholds a required extension would return a resource that
    ///     violates its own type, so the request fails as a configuration error instead of returning it. The caller
    ///     learns nothing about the grant; the operator gets the resource type and the extension.
    ///     https://www.rfc-editor.org/rfc/rfc7643#section-6
    /// </remarks>
    internal static void Require(
        IServiceProvider services,
        ScimResourceTypeDefinition type,
        ScimProvisioningAccess access
    )
    {
        foreach (var extension in type.Extensions)
        {
            if (!extension.Required
                || access.CanReadSchema(extension.Schema.Id))
            {
                continue;
            }

            Unreadable(
                services
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(ScimRequiredExtensions)),
                type.Name,
                extension.Schema.Id);

            throw new ScimProtocolException(ScimHttpStatusCodes.ServiceUnavailable, null, UnavailableDetail);
        }
    }

    [LoggerMessage(
        EventId = 1603,
        EventName = "ScimRequiredExtensionUnreadable",
        Level = LogLevel.Error,
        Message = "The access resolved for resource type {ResourceType} reads the resource type but not its required "
            + "extension {Extension}. Grant read access to the extension schema or remove the resource type from the "
            + "grant.")]
    private static partial void Unreadable(
        ILogger logger,
        string resourceType,
        string extension
    );
}
