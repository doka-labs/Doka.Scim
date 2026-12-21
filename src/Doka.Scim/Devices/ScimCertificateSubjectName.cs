namespace Doka.Scim;

/// <summary>Validates the configured RFC 9944 SAN dNSName or RFC 4514 distinguished-name text.</summary>
[PublicAPI]
public static partial class ScimCertificateSubjectName
{
    private static readonly FrozenSet<string> s_attributeDescriptors = new[]
    {
        "CN",
        "L",
        "ST",
        "O",
        "OU",
        "C",
        "STREET",
        "DC",
        "UID",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks the syntax shared by SCIM enrollment and trusted service access.</summary>
    public static bool IsValid(
        string value
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0)
        {
            return false;
        }

        return value.Contains('=', StringComparison.Ordinal)
            ? IsDistinguishedName(value.AsSpan())
            : IsDnsName(value.AsSpan());
    }

    private static bool IsDnsName(
        ReadOnlySpan<char> name
    )
    {
        if (name.EndsWith('.'))
        {
            name = name[..^1];
        }

        if (name.Length is 0 or > 253
            || name.EndsWith('.')
            || (name.Count('.') == 3 && IPAddress.TryParse(name, out _)))
        {
            return false;
        }

        foreach (var range in name.Split('.'))
        {
            var label = name[range];
            if (label.Length is 0 or > 63
                || label[0] == '-'
                || label[^1] == '-')
            {
                return false;
            }

            foreach (var character in label)
            {
                if (!char.IsAsciiLetterOrDigit(character)
                    && character != '-')
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsDistinguishedName(
        ReadOnlySpan<char> name
    )
    {
        while (!name.IsEmpty)
        {
            var equals = name.IndexOf('=');
            if (equals <= 0
                || !IsAttributeType(name[..equals]))
            {
                return false;
            }

            var attribute = name[..equals];
            name = name[(equals + 1)..];
            var length = name.StartsWith('#')
                ? HexValueLength(name, attribute)
                : TextValueLength(name);

            if (length < 0)
            {
                return false;
            }

            if (length == name.Length)
            {
                return true;
            }

            name = name[(length + 1)..];
        }

        return false;
    }

    private static bool IsAttributeType(
        ReadOnlySpan<char> value
    )
    {
        if (!char.IsAsciiDigit(value[0]))
        {
            return !value.ContainsAnyExceptInRange('A', 'z')
                && s_attributeDescriptors
                    .GetAlternateLookup<ReadOnlySpan<char>>()
                    .Contains(value);
        }

        var index = 0;
        var first = -1;
        foreach (var range in value.Split('.'))
        {
            var part = value[range];
            if (part.IsEmpty
                || part.ContainsAnyExceptInRange('0', '9')
                || (part.Length > 1 && part[0] == '0'))
            {
                return false;
            }

            if (index == 0)
            {
                if (part.Length > 1
                    || part[0] > '2')
                {
                    return false;
                }

                first = part[0] - '0';
            }
            else if (index == 1
                && first < 2
                && (part.Length > 2 || (part.Length == 2 && part[0] > '3')))
            {
                return false;
            }

            index++;
        }

        return index >= 2;
    }

    private static int TextValueLength(
        ReadOnlySpan<char> value
    )
    {
        var endsWithSpace = false;
        var i = 0;
        while (i < value.Length
            && value[i] is not (',' or '+'))
        {
            var current = value[i];
            endsWithSpace = current == ' ';
            if (current == '\\')
            {
                var consumed = EscapeLength(value[i..]);
                if (consumed == 0)
                {
                    return -1;
                }

                i += consumed;
                continue;
            }

            if (current is '\0' or '"' or ';' or '<' or '>'
                || (i == 0 && current == ' '))
            {
                return -1;
            }

            if (Rune.DecodeFromUtf16(value[i..], out _, out var count) != OperationStatus.Done)
            {
                return -1;
            }

            i += count;
        }

        return endsWithSpace
            ? -1
            : i;
    }

    private static int EscapeLength(
        ReadOnlySpan<char> value
    )
    {
        if (value.Length >= 2
            && " \"#+,;<=>\\".Contains(value[1], StringComparison.Ordinal))
        {
            return 2;
        }

        // WHY: Each non-ASCII scalar can occupy at most four escaped UTF-8 octets.
        Span<byte> octets = stackalloc byte[4];
        var offset = 0;
        for (var i = 0; i < octets.Length && value.Length - offset >= 3 && value[offset] == '\\'; i++)
        {
            if (Convert.FromHexString(value.Slice(offset + 1, 2), octets.Slice(i, 1), out _, out _)
                != OperationStatus.Done)
            {
                return 0;
            }

            offset += 3;
            var status = Rune.DecodeFromUtf8(octets[..(i + 1)], out _, out _);
            if (status == OperationStatus.Done)
            {
                return offset;
            }

            if (status != OperationStatus.NeedMoreData)
            {
                return 0;
            }
        }

        return 0;
    }
}
