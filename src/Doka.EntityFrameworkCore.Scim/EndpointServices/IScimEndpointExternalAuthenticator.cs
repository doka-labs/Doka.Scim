namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted host's external authenticator for EndpointApps enrolled without a certificate or token.</summary>
[PublicAPI]
public interface IScimEndpointExternalAuthenticator
{
    /// <summary>Checks the receiver's current prearranged credential and its exact connection, binding and
    /// expiry.</summary>
    Task<DateTimeOffset?> VerifyAsync(
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer,
        CancellationToken cancellationToken
    );
}
