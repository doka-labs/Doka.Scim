using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Converts a hexadecimal SCIM ordering prefix to the binary representation used by the MariaDB and MySQL index.
/// </summary>
[PublicAPI]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimIdOrderPrefixConverter : ValueConverter<string, byte[]>
{
    /// <summary>Creates the reversible converter used by host-generated EF models.</summary>
    public ScimIdOrderPrefixConverter() : base(
        key => Convert.FromHexString(key),
        bytes => Convert.ToHexString(bytes)) { }
}
