namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Checks the effective source-bound inventory contract for an authenticated Entra connection.</summary>
[PublicAPI]
public interface IScimEntraProfileVerifier
{
    /// <summary>Requires a successfully activated connection in the authorized source.</summary>
    Task EnsureActiveAsync(
        ScimProvisioningScope scope,
        string connectionId,
        CancellationToken cancellationToken
    );
}
