namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Authenticates the trusted terminator and verifies provenance, replay and same-request binding before releasing
///     transport facts.
/// </summary>
[PublicAPI]
public interface IScimEndpointTerminator
{
    /// <summary>Validates evidence from the configured trusted carrier. Returning null denies the request.</summary>
    Task<ScimEndpointAttestation?> VerifyAsync(
        ScimEndpointAccess access,
        Guid receivingRequest,
        CancellationToken cancellationToken
    );
}
