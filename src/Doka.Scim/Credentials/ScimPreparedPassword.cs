namespace Doka.Scim;

/// <summary>Owns the transient UTF-8 bytes of a prepared password until disposal.</summary>
[PublicAPI]
public sealed class ScimPreparedPassword : IDisposable
{
    private byte[]? _bytes;

    internal ScimPreparedPassword(
        byte[] bytes
    )
    {
        _bytes = bytes;
    }

    /// <summary>Clears the owned credential bytes.</summary>
    public void Dispose()
    {
        if (_bytes is { } bytes)
        {
            CryptographicOperations.ZeroMemory(bytes);
            _bytes = null;
        }
    }

    /// <summary>Gets the complete prepared credential for immediate use in an authorized verifier or policy.</summary>
    /// <remarks>The returned span is valid until disposal. The caller owns any copies it makes.</remarks>
    public ReadOnlySpan<byte> GetUtf8Bytes()
    {
        ObjectDisposedException.ThrowIf(_bytes is null, this);
        return _bytes;
    }
}
