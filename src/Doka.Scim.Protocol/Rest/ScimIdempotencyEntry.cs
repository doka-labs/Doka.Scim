namespace Doka.Scim.Protocol.Rest;

/// <summary>The fingerprint of the request that holds an idempotency key, and the receipt of its answer.</summary>
[PublicAPI]
public sealed class ScimIdempotencyEntry
{
    /// <summary>Describes a stored reservation.</summary>
    /// <param name="fingerprint">The fingerprint of the request that reserved the key.</param>
    /// <param name="receipt">The receipt of the answer, or null while the request is outstanding.</param>
    public ScimIdempotencyEntry(
        byte[] fingerprint,
        ScimIdempotencyReceipt? receipt
    )
    {
        ArgumentNullException.ThrowIfNull(fingerprint);
        Fingerprint = fingerprint;
        Receipt = receipt;
    }

    /// <summary>Gets the fingerprint of the request that reserved the key.</summary>
    public ReadOnlyMemory<byte> Fingerprint { get; }

    /// <summary>Gets the receipt of the answer, or null while the request is outstanding.</summary>
    public ScimIdempotencyReceipt? Receipt { get; }
}
