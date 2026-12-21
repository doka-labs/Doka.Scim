namespace Doka.Scim;

internal static class ScimDeviceCredentialFormats
{
    internal static bool IsDppPublicKey(
        string? text
    )
    {
        if (text?.Length is not (80 or 96 or 120)
            || !TryDecodeBase64(text, out var bytes))
        {
            return false;
        }

        try
        {
            var reader = new AsnReader(bytes, AsnEncodingRules.DER);
            var sequence = reader.ReadSequence();
            reader.ThrowIfNotEmpty();
            var algorithm = sequence.ReadSequence();
            if (algorithm.ReadObjectIdentifier() != "1.2.840.10045.2.1")
            {
                return false;
            }

            var curve = ScimDppCurve.FromIdentifier(algorithm.ReadObjectIdentifier());
            algorithm.ThrowIfNotEmpty();
            var point = sequence.ReadBitString(out var unusedBits);
            sequence.ThrowIfNotEmpty();

            return unusedBits == 0 && curve?.CanImport(point) == true;
        }
        catch (AsnContentException)
        {
            return false;
        }
    }

    internal static bool IsCertificate(
        string? text
    )
    {
        if (text is null
            || !TryDecodeBase64(text, out var bytes))
        {
            return false;
        }

        return ScimDerCertificate.IsValid(bytes);
    }

    private static bool TryDecodeBase64(
        string text,
        out byte[] bytes
    )
    {
        bytes = [];
        if (text.Length == 0
            || text.Any(char.IsWhiteSpace))
        {
            return false;
        }

        try
        {
            bytes = Convert.FromBase64String(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
