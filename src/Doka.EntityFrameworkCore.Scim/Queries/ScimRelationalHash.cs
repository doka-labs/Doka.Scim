namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimRelationalHash
{
    internal const string SqliteFunction = "doka_scim_sha256_ascii";

    internal static string Sha256Ascii(
        string value
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Ascii.IsValid(value))
        {
            throw new ArgumentException("Canonical digest material must be ASCII.", nameof(value));
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(value)));
    }
}
