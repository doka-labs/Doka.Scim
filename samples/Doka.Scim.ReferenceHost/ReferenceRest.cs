namespace Doka.Scim.ReferenceHost;

/// <summary>
///     The REST channel of the reference host: users of the mounted User type in a customer record format below
/// <c>/scim/v2/{Scim:Rest:Prefix}/users/{personnelNumber}</c>.
/// </summary>
internal static class ReferenceRest
{
    /// <summary>
    ///     Builds the channel options when <c>Scim:Rest:Prefix</c> is set, or returns null for a host without a REST
    ///     channel.
    /// </summary>
    internal static ScimRestChannelOptions? Options(
        IConfiguration configuration
    ) => configuration["Scim:Rest:Prefix"] is { Length: > 0 } prefix
        ? new ScimRestChannelOptions(
            prefix,
            new ScimRestResource(
                new ScimImportMap(
                    ReferenceAccess.Types[0],
                    [
                        new ScimImportField(["personnelNumber"], new ScimFilterPath(null, "externalId", null)),
                        new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                        new ScimImportField(["displayName"], new ScimFilterPath(null, "displayName", null)),
                    ]),
                ["personnelNumber"],
                new ScimFilterPath(null, "externalId", null)),
            null)
        : null;
}
