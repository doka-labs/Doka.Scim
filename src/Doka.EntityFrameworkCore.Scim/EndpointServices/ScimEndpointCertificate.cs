namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Qualified anchors and peer name installed by an authorized certificate enrollment.</summary>
[PublicAPI]
public sealed record ScimEndpointCertificate(
    string SubjectName,
    IReadOnlyList<X509Certificate2> Anchors,
    IReadOnlyList<X509Certificate2> Intermediates
)
{
    /// <summary>
    ///     Use the receiver's qualified CRL/OCSP infrastructure when supplied. Otherwise the native online chain policy
    ///     applies.
    /// </summary>
    public IScimEndpointRevocation? Revocation { get; init; }

    /// <summary>
    ///     Optional matching-rule provider for a registered full subject DN. It receives the validated leaf's complete
    ///     X.501 Name.
    /// </summary>
    public IScimEndpointDnMatcher? DistinguishedNames { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimEndpointCertificate);
}
