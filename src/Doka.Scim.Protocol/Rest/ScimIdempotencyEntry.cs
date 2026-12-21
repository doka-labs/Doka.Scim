namespace Doka.Scim.Protocol.Rest;

/// <summary>The fingerprint of the request that holds an idempotency key, and its protected answer.</summary>
[PublicAPI]
public sealed class ScimIdempotencyEntry
{
    /// <summary>Describes a stored reservation.</summary>
    /// <param name="fingerprint">The fingerprint of the request that reserved the key.</param>
    /// <param name="answer">The protected answer, or null while the request is outstanding.</param>
    public ScimIdempotencyEntry(
        byte[] fingerprint,
        byte[]? answer
    )
    {
        ArgumentNullException.ThrowIfNull(fingerprint);
        Fingerprint = fingerprint;

        // WHY: A null array converts implicitly to an empty memory, which would read as a completed empty answer.
        if (answer is not null)
        {
            Answer = answer;
        }
    }

    /// <summary>Gets the fingerprint of the request that reserved the key.</summary>
    public ReadOnlyMemory<byte> Fingerprint { get; }

    /// <summary>Gets the protected answer, or null while the request is outstanding.</summary>
    public ReadOnlyMemory<byte>? Answer { get; }
}
