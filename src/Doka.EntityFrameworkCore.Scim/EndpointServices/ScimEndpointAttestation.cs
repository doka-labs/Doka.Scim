namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Qualified terminator output bound to a single live request. A proven leaf means the issuing terminator
///     verified possession in the same handshake.
/// </summary>
[PublicAPI]
public sealed record ScimEndpointAttestation(
    Guid ReceivingRequest,
    Guid Connection,
    string Tenant,
    string Service,
    IPAddress Address,
    X509Certificate2? ProvenLeaf,
    DateTimeOffset ValidUntil
)
{
    /// <summary>
    ///     SHA-256 of the token observed in this exact authenticated request for token or dual mode. Empty for other
    ///     modes.
    /// </summary>
    public ReadOnlyMemory<byte> TokenDigest { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimEndpointAttestation);
}
