using System.Buffers.Text;

namespace Doka.Scim.Protocol.Resources;

internal static class ScimBinaryValue
{
    internal static bool IsValid(
        ScimAttributeDefinition field,
        string? text
    )
    {
        if (field.Type != ScimAttributeType.Binary
            || text is null)
        {
            return false;
        }

        var data = text
            .AsSpan()
            .TrimEnd('=');

        var padding = text.Length - data.Length;
        if (data.Length % 4 == 1
            || padding > 2
            || ((padding > 0 || field.RequiresBinaryPadding) && text.Length % 4 != 0))
        {
            return false;
        }

        var url = field.BinaryEncoding == ScimBinaryEncoding.Base64Url;
        foreach (var character in data)
        {
            if (!char.IsAsciiLetterOrDigit(character)
                && !(url
                    ? character is '-' or '_'
                    : character is '+' or '/'))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryDecode(
        ScimAttributeDefinition field,
        string? text,
        out byte[] bytes
    )
    {
        if (text is null
            || !IsValid(field, text))
        {
            bytes = [];
            return false;
        }

        if (field.BinaryEncoding == ScimBinaryEncoding.Base64Url)
        {
            bytes = DecodeUrl(
                text
                    .AsSpan()
                    .TrimEnd('='));

            return true;
        }

        var standard = text;
        var missing = (4 - standard.Length % 4) % 4;
        bytes = Convert.FromBase64String(
            missing == 0
                ? standard
                : standard.PadRight(checked(standard.Length + missing), '='));

        return true;
    }

    private static byte[] DecodeUrl(
        ReadOnlySpan<char> data
    )
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var tail = data.Length % 4;
        var discarded = tail switch { 2 => 15, 3 => 3, _ => 0 };
        if (discarded == 0
            || (alphabet.IndexOf(data[^1], StringComparison.Ordinal) & discarded) == 0)
        {
            return Base64Url.DecodeFromChars(data);
        }

        // WHY: The framework rejects nonzero unused bits. Preserve the existing decoder policy for this final quantum
        // only.
        var prefix = data.Length - tail;
        var bytes = new byte[prefix / 4 * 3 + tail - 1];
        var written = Base64Url.DecodeFromChars(data[..prefix], bytes);
        Span<char> quantum = stackalloc char[3];
        data[prefix..]
            .CopyTo(quantum);

        quantum[tail - 1] = alphabet[alphabet.IndexOf(data[^1], StringComparison.Ordinal) & ~discarded];
        Base64Url.DecodeFromChars(quantum[..tail], bytes.AsSpan(written));

        return bytes;
    }

    internal static string Encode(
        ScimAttributeDefinition field,
        ReadOnlySpan<byte> bytes
    )
    {
        if (field.BinaryEncoding == ScimBinaryEncoding.Base64)
        {
            return Convert.ToBase64String(bytes);
        }

        var url = Base64Url.EncodeToString(bytes);
        var padding = (4 - url.Length % 4) % 4;

        return field.RequiresBinaryPadding && padding > 0
            ? url.PadRight(checked(url.Length + padding), '=')
            : url;
    }
}
