namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Service-owned adapter for token validation and previously arranged external authentication.</summary>
[PublicAPI]
public interface IScimEndpointCredentials
{
    /// <summary>Checks the peer's presented token against this exact installed binding's case-sensitive
    /// credential.</summary>
    Task<bool> VerifyTokenAsync(
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer,
        ReadOnlyMemory<byte> token,
        CancellationToken cancellationToken
    );

    /// <summary>Verifies the prearranged identity for this connection, binding and current credential
    /// revision.</summary>
    Task<DateTimeOffset?> VerifyExternalAsync(
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer,
        CancellationToken cancellationToken
    );
}
