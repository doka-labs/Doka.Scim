namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authoritative revocation evidence bound to every non-anchor certificate in the validated chain.</summary>
[PublicAPI]
public interface IScimEndpointRevocation
{
    /// <summary>
    ///     Returns the exclusive validity limit of a positive not-revoked status for exactly this issuer and
    ///     certificate.
    ///     Unknown and revoked return null.
    /// </summary>
    Task<DateTimeOffset?> CheckAsync(
        ScimEndpointBindingId binding,
        X509Certificate2 certificate,
        X509Certificate2 issuer,
        CancellationToken cancellationToken
    );
}
