namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Argon2id version 19 provider for a host-qualified implementation. Writes the complete requested
/// tag.</summary>
[PublicAPI]
public interface IScimPasswordCryptography
{
    /// <summary>Derives the full output from binary input. Returns only after all work and cleanup end.</summary>
    void Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        int memoryKiB,
        int iterations,
        int lanes,
        Span<byte> tag
    );
}
