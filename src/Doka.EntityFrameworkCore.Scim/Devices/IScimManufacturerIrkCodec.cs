namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Decodes a deployment's agreed BLE identity resolving key representation for the tenant-wide IRK
/// uniqueness.</summary>
[PublicAPI]
public interface IScimManufacturerIrkCodec
{
    /// <summary>Decodes the entire input into the supplied 16-byte buffer. Return the number of bytes written, or zero
    /// for an invalid representation.</summary>
    int Decode(
        ReadOnlySpan<char> text,
        Span<byte> destination
    );
}
