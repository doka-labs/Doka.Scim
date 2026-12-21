namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimOperationCapabilities
{
    internal static void CheckMethod(
        ScimProvisioningAccess access,
        string method
    )
    {
        if (method == ScimHttpMethods.Patch
            && access.Capabilities?.Patch == false)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotImplemented, null, "PATCH is disabled.");
        }
    }

    internal static async Task<ScimServiceCapabilities?> ResolveAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string? channelId,
        ScimChannelKind kind,
        ScimProvisioningAccess operation,
        CancellationToken cancellationToken
    )
    {
        if (ScimChannelDiscoveryResolver.Find(services, channelId, kind) is not { } resolver)
        {
            return null;
        }

        var discovery = await resolver
            .ResolveAsync(caller, ScimDiscoveryEndpoint.ServiceProviderConfig, cancellationToken)
            .ConfigureAwait(false);

        return discovery?.TenantId == operation.Scope.TenantId
            && discovery.SourceId == operation.Scope.SourceId
            && discovery.ServiceBase == operation.ServiceBase
                ? discovery.Capabilities
                : null;
    }
}
