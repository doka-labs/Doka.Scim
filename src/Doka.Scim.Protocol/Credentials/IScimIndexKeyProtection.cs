namespace Doka.Scim.Protocol.Credentials;

/// <summary>Wraps operational search-index keys using the host's retained long-term protection anchor.</summary>
[PublicAPI]
public interface IScimIndexKeyProtection
{
    /// <summary>Returns a durable authenticated envelope bound to the specified index key identity.</summary>
    byte[] Protect(
        ScimIndexKeyBinding binding,
        byte[] operationalKey
    );

    /// <summary>
    ///     Reprotects the same operational key with the host's current wrapping key and clears the temporary plaintext.
    /// </summary>
    byte[] Rewrap(
        ScimIndexKeyBinding binding,
        byte[] envelope
    )
    {
        var key = OpenForUse(this, binding, envelope);
        try
        {
            return ProtectForStorage(this, binding, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    ///     Opens an envelope for the same trusted binding. The caller must clear the returned key after use.
    /// </summary>
    byte[] Unprotect(
        ScimIndexKeyBinding binding,
        byte[] envelope
    );

    internal static byte[] OpenForUse(
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        byte[] envelope
    )
    {
        ArgumentNullException.ThrowIfNull(envelope);

        // WHY: A host can decrypt in place. Keep the original ciphertext for the comparison and give the caller
        // ownership of the recovered key.
        var input = envelope.ToArray();
        byte[]? recovered = null;
        try
        {
            var key = protection.Unprotect(binding, input);
            if (key is not { Length: > 0 })
            {
                throw new CryptographicException("Missing operational index key material.");
            }

            if (CryptographicOperations.FixedTimeEquals(key, envelope))
            {
                throw new CryptographicException("The protection service returned the unopened envelope.");
            }

            recovered = key;

            return key;
        }
        finally
        {
            if (!ReferenceEquals(recovered, input))
            {
                CryptographicOperations.ZeroMemory(input);
            }
        }
    }

    internal static byte[] ProtectForStorage(
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        byte[] key
    )
    {
        var input = key.ToArray();
        try
        {
            var wrapped = protection.Protect(binding, input);
            if (wrapped is not { Length: > 0 })
            {
                throw new CryptographicException("Missing protected operational index key material.");
            }

            if (CryptographicOperations.FixedTimeEquals(wrapped, key))
            {
                CryptographicOperations.ZeroMemory(wrapped);
                throw new CryptographicException("The protection service returned unwrapped operational key material.");
            }

            return ReferenceEquals(wrapped, input)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                ? wrapped.ToArray()
                : wrapped;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
        }
    }
}
