namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Provides stable, keyed commitment tags exclusively for explicitly authorized private uniqueness
/// claims.</summary>
/// <remarks>
///     The host protects the secret outside the database. Keep one stable key across every writer in the uniqueness
///     domain; replacing it requires atomic rekeying of the domain. A global claim requires a shared coordination
///     store.
///     Repeated use of a value can be linked within that field and domain across database snapshots.
/// </remarks>
[PublicAPI]
public interface IScimPrivateUniquenessAuthority
{
    /// <summary>Computes a 32-byte keyed MAC on an already domain-separated commitment input. Never log the input or
    /// tag.</summary>
    byte[] CreateTag(
        ReadOnlySpan<byte> commitment
    );
}
