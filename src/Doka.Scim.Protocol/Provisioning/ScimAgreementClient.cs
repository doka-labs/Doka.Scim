namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Identifies the authenticated client whose agreements apply to a request.</summary>
internal static class ScimAgreementClient
{
    /// <summary>Gets the client the host identifies for an authenticated caller, or null.</summary>
    internal static string? Identify(
        IScimClientAgreementAuthority? authority,
        ClaimsPrincipal caller,
        string tenant,
        string source
    ) => authority is null || caller.Identities.All(identity => !identity.IsAuthenticated)
        ? null
        : authority.IdentifyClient(caller, tenant, source) is { Length: > 0 } client
            ? client
            : null;

    /// <summary>Checks before a queued execution that the caller is still the client of the agreement.</summary>
    internal static bool IsStill(
        string client,
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningScope scope
    ) => Identify(services.GetService<IScimClientAgreementAuthority>(), caller, scope.TenantId, scope.SourceId)
        == client;
}
