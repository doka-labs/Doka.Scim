namespace Doka.Scim;

public static partial class ScimCertificateSubjectName
{
    private static int HexValueLength(
        ReadOnlySpan<char> value,
        ReadOnlySpan<char> attribute
    )
    {
        var end = value.IndexOfAny(',', '+');
        end = end < 0
            ? value.Length
            : end;

        var hex = value[1..end];
        if (hex.IsEmpty
            || (hex.Length & 1) != 0)
        {
            return -1;
        }

        var bytes = new byte[hex.Length / 2];
        if (Convert.FromHexString(hex, bytes, out _, out _) != OperationStatus.Done)
        {
            return -1;
        }

        return IsSingleBerValue(bytes) && AttributeAcceptsBer(attribute, bytes)
            ? end
            : -1;
    }

    private static bool AttributeAcceptsBer(
        ReadOnlySpan<char> attribute,
        byte[] bytes
    )
    {
        var country = attribute.Equals("C", StringComparison.OrdinalIgnoreCase) || attribute is "2.5.4.6";
        var domain = attribute.Equals("DC", StringComparison.OrdinalIgnoreCase)
            || attribute is "0.9.2342.19200300.100.1.25";

        var directoryString = !char.IsAsciiDigit(attribute[0])
            || attribute is "2.5.4.3"
                or "2.5.4.7"
                or "2.5.4.8"
                or "2.5.4.10"
                or "2.5.4.11"
                or "2.5.4.9"
                or "0.9.2342.19200300.100.1.1";

        if (!country
            && !domain
            && !directoryString)
        {
            return true;
        }

        try
        {
            var reader = new AsnReader(bytes, AsnEncodingRules.BER);
            var tag = reader.PeekTag();
            if (tag.TagClass != TagClass.Universal)
            {
                return false;
            }

            var type = (UniversalTagNumber)tag.TagValue;
            if (country)
            {
                return type == UniversalTagNumber.PrintableString
                    && reader.ReadCharacterString(type)
                        .Length
                    == 2;
            }

            if (domain)
            {
                return type == UniversalTagNumber.IA5String
                    && reader.ReadCharacterString(type)
                        .Length
                    > 0;
            }

            if (type == UniversalTagNumber.UniversalString)
            {
                var content = new byte[bytes.Length];

                return reader.TryReadCharacterStringBytes(content, tag, out var written)
                    && written > 0
                    && new UTF32Encoding(true, false, true).GetCharCount(content, 0, written) > 0;
            }

            return type is UniversalTagNumber.UTF8String
                    or UniversalTagNumber.PrintableString
                    or UniversalTagNumber.BMPString
                    or UniversalTagNumber.TeletexString
                && reader.ReadCharacterString(type)
                    .Length
                > 0;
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

    private static bool IsSingleBerValue(
        ReadOnlySpan<byte> bytes
    )
    {
        // WHY: BER permits indefinite constructed values. Walk each header once and keep the enclosing limits.
        var offset = 0;
        var containers = new Stack<(int Limit, bool Indefinite)>();
        var limit = bytes.Length;
        var indefinite = false;
        while (offset < limit)
        {
            if (!Asn1Tag.TryDecode(bytes[offset..limit], out var tag, out var tagBytes))
            {
                return false;
            }

            offset += tagBytes;
            if (offset >= limit)
            {
                return false;
            }

            int prefix = bytes[offset++];
            if (tag is { TagClass: TagClass.Universal, TagValue: 0 })
            {
                if (!indefinite
                    || tag.IsConstructed
                    || prefix != 0
                    || !containers.TryPop(out var outer))
                {
                    return false;
                }

                (limit, indefinite) = outer;
            }
            else if (prefix == 0x80)
            {
                if (!tag.IsConstructed)
                {
                    return false;
                }

                containers.Push((limit, indefinite));
                indefinite = true;
                continue;
            }
            else
            {
                if (!TryReadDefiniteLength(bytes, prefix, limit, ref offset, out var length)
                    || length > limit - offset)
                {
                    return false;
                }

                if (tag.IsConstructed
                    && length > 0)
                {
                    containers.Push((limit, indefinite));
                    limit = offset + length;
                    indefinite = false;
                    continue;
                }

                offset += length;
            }

            while (offset == limit
                && !indefinite
                && containers.TryPop(out var parent))
            {
                (limit, indefinite) = parent;
            }

            if (containers.Count == 0
                && !indefinite)
            {
                return offset == bytes.Length;
            }
        }

        return false;
    }

    private static bool TryReadDefiniteLength(
        ReadOnlySpan<byte> bytes,
        int prefix,
        int limit,
        ref int offset,
        out int length
    )
    {
        length = prefix;
        if (prefix < 0x80)
        {
            return true;
        }

        var octets = prefix & 0x7f;
        if (prefix == 0xff
            || octets > limit - offset)
        {
            return false;
        }

        length = 0;
        while (octets-- > 0)
        {
            if (length > int.MaxValue >> 8)
            {
                return false;
            }

            length = (length << 8) | bytes[offset++];
        }

        return true;
    }
}
