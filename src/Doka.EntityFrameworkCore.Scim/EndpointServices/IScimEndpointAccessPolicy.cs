namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted selection and atomic authorization at the actual service's effect boundary.</summary>
[PublicAPI]
public interface IScimEndpointAccessPolicy
{
    /// <summary>
    ///     Resolves candidates from the current installed tenant, source, service and device grants, including any
    ///     trusted ambiguity resolution.
    /// </summary>
    Task<ScimEndpointSelection?> SelectAsync(
        ScimEndpointAccess access,
        ScimEndpointPeer peer,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Atomically rechecks the exact membership, grant, revisions, connection and deadline, and admits only the
    ///     requested service operation.
    /// </summary>
    Task<bool> UseIfCurrentAsync(
        ScimEndpointAccess access,
        ScimEndpointDecision decision,
        CancellationToken cancellationToken
    );
}
