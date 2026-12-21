namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Grants no provisioning access, as a host does for a caller without any resource rights.</summary>
internal sealed class ScimDeniedProvisioningResolver : IScimProvisioningAccessResolver
{
    public ValueTask<ScimProvisioningAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimResourceTypeDefinition resourceType,
        ScimProvisioningOperation operation,
        string? resourceId,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<ScimProvisioningAccess?>(null);
}
