namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Verifies the current scoped object and method-specific store authorization before a subject redirect.
/// </summary>
[PublicAPI]
public interface IScimSubjectRedirectStore
{
    /// <summary>
    ///     Tests the permanent alias target for GET, HEAD, PUT, PATCH or DELETE, without executing the operation.
    /// </summary>
    Task<bool> CanRedirectAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        string method,
        CancellationToken cancellationToken
    );
}
