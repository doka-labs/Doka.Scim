namespace Doka.Scim;

public static partial class ScimCertificateSubjectName
{
    private static readonly FrozenDictionary<string, string> s_oids =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CN"] = "2.5.4.3",
            ["L"] = "2.5.4.7",
            ["ST"] = "2.5.4.8",
            ["O"] = "2.5.4.10",
            ["OU"] = "2.5.4.11",
            ["C"] = "2.5.4.6",
            ["STREET"] = "2.5.4.9",
            ["DC"] = "0.9.2342.19200300.100.1.25",
            ["UID"] = "0.9.2342.19200300.100.1.1",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Compares a full RFC 4514 name to every RDN and AVA of a signed subject. Unknown ASN.1 syntaxes require an
    ///     exact encoded value.
    /// </summary>
    public static bool MatchesDistinguishedName(
        string expected,
        X500DistinguishedName actual
    )
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        if (!expected.Contains('=', StringComparison.Ordinal)
            || !IsValid(expected))
        {
            return false;
        }

        try
        {
            var rdns = ReadRelativeNames(actual);
            var input = expected.AsSpan();
            while (rdns.TryPop(out var fields))
            {
                while (true)
                {
                    if (!TryRemoveAttribute(ref input, fields))
                    {
                        return false;
                    }

                    if (input.IsEmpty
                        || input[0] != '+')
                    {
                        break;
                    }

                    input = input[1..];
                }

                if (fields.Count != 0)
                {
                    return false;
                }

                if (input.IsEmpty)
                {
                    return rdns.Count == 0;
                }

                input = input[1..];
            }

            return false;
        }
        catch (AsnContentException)
        {
            return false;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static Stack<List<(string Oid, ReadOnlyMemory<byte> Encoded)>> ReadRelativeNames(
        X500DistinguishedName actual
    )
    {
        var signed = new AsnReader(actual.RawData, AsnEncodingRules.DER).ReadSequence();
        var rdns = new Stack<List<(string Oid, ReadOnlyMemory<byte> Encoded)>>();
        while (signed.HasData)
        {
            var set = signed.ReadSetOf();
            var entries = new List<(string, ReadOnlyMemory<byte>)>();
            while (set.HasData)
            {
                var pair = set.ReadSequence();
                entries.Add((pair.ReadObjectIdentifier(), pair.ReadEncodedValue()));
                pair.ThrowIfNotEmpty();
            }

            rdns.Push(entries);
        }

        return rdns;
    }

    private static bool TryRemoveAttribute(
        ref ReadOnlySpan<char> input,
        List<(string Oid, ReadOnlyMemory<byte> Encoded)> fields
    )
    {
        var split = input.IndexOf('=');
        if (split < 1)
        {
            return false;
        }

        var name = input[..split]
            .ToString();

        var oid = s_oids.GetValueOrDefault(name, name);
        input = input[(split + 1)..];
        var encoded = input.StartsWith('#');
        var length = encoded
            ? HexValueLength(input, name)
            : TextValueLength(input);

        if (length < 0)
        {
            return false;
        }

        var text = encoded
            ? ""
            : Unescape(input[..length]);

        var exact = encoded
            ? Convert.FromHexString(input[1..length])
            : null;

        var match = fields.FindIndex(field => field.Oid == oid && MatchValue(oid, text, exact, field.Encoded));

        if (match < 0)
        {
            return false;
        }

        fields.RemoveAt(match);
        input = input[length..];

        return true;
    }

    private static bool MatchValue(
        string oid,
        string expected,
        byte[]? expectedEncoding,
        ReadOnlyMemory<byte> encoded
    )
    {
        if (!s_oids.Values.Contains(oid, StringComparer.Ordinal))
        {
            return expectedEncoding is not null
                && expectedEncoding
                    .AsSpan()
                    .SequenceEqual(encoded.Span);
        }

        var domain = oid == "0.9.2342.19200300.100.1.25";
        var signed = DirectoryValue(encoded, domain);
        if (signed is null)
        {
            return false;
        }

        if (expectedEncoding is not null)
        {
            var decoded = DirectoryValue(expectedEncoding, domain);
            if (decoded is null)
            {
                return false;
            }

            expected = decoded;
        }

        if (domain)
        {
            return !expected.Contains('.', StringComparison.Ordinal)
                && IsDnsName(expected)
                && signed.Equals(expected, StringComparison.OrdinalIgnoreCase);
        }

        var key = ScimDirectoryPreparation.Instance.Prepare(expected);

        return key is not null && key == ScimDirectoryPreparation.Instance.Prepare(signed);
    }

    private static string? DirectoryValue(
        ReadOnlyMemory<byte> encoded,
        bool domain
    )
    {
        var reader = new AsnReader(encoded, AsnEncodingRules.BER);
        var tag = reader.PeekTag();
        if (tag.TagClass != TagClass.Universal)
        {
            return null;
        }

        var kind = (UniversalTagNumber)tag.TagValue;
        if (domain)
        {
            return kind == UniversalTagNumber.IA5String
                ? reader.ReadCharacterString(kind)
                : null;
        }

        if (kind == UniversalTagNumber.UniversalString)
        {
            var content = new byte[encoded.Length];

            return reader.TryReadCharacterStringBytes(content, tag, out var written)
                ? new UTF32Encoding(true, false, true).GetString(content, 0, written)
                : null;
        }

        return kind is UniversalTagNumber.PrintableString
            or UniversalTagNumber.UTF8String
            or UniversalTagNumber.BMPString
            or UniversalTagNumber.TeletexString
            ? reader.ReadCharacterString(kind)
            : null;
    }

    private static string Unescape(
        ReadOnlySpan<char> text
    )
    {
        var result = new StringBuilder(text.Length);
        Span<byte> octets = stackalloc byte[4];
        while (!text.IsEmpty)
        {
            if (text[0] != '\\')
            {
                var next = text.IndexOf('\\');
                if (next < 0)
                {
                    result.Append(text);
                    break;
                }

                result.Append(text[..next]);
                text = text[next..];
            }

            var chars = EscapeLength(text);
            if (chars == 2)
            {
                result.Append(text[1]);
            }
            else
            {
                for (var i = 0; i < chars / 3; i++)
                {
                    _ = Convert.FromHexString(text.Slice(i * 3 + 1, 2), octets.Slice(i, 1), out _, out _);
                }

                result.Append(Encoding.UTF8.GetString(octets[..(chars / 3)]));
            }

            text = text[chars..];
        }

        return result.ToString();
    }
}
