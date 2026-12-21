namespace Doka.Scim;

internal static class ScimDerCertificate
{
    internal static bool IsValid(
        ReadOnlyMemory<byte> bytes
    )
    {
        try
        {
            var input = new AsnReader(bytes, AsnEncodingRules.DER);
            var certificate = input.ReadSequence();
            input.ThrowIfNotEmpty();
            using var parsed = X509CertificateLoader.LoadCertificate(bytes.Span);

            return parsed.RawDataMemory.Span.SequenceEqual(bytes.Span)
                && HasCanonicalTbsFields(
                    certificate
                        .Clone()
                        .ReadSequence())
                && HasCanonicalContents(certificate);
        }
        catch (AsnContentException)
        {
            return false;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool HasCanonicalTbsFields(
        AsnReader tbs
    )
    {
        var version = new Asn1Tag(TagClass.ContextSpecific, 0, true);
        if (tbs.PeekTag() == version)
        {
            var explicitVersion = tbs.ReadSequence(version);
            if (!explicitVersion.TryReadInt32(out var number)
                || number is not (1 or 2))
            {
                return false;
            }

            explicitVersion.ThrowIfNotEmpty();
        }

        var extensions = new Asn1Tag(TagClass.ContextSpecific, 3, true);
        while (tbs.HasData)
        {
            var tag = tbs.PeekTag();
            if (tag is { TagClass: TagClass.ContextSpecific, TagValue: 1 or 2 })
            {
                if (!tbs.TryReadPrimitiveBitString(out _, out _, tag))
                {
                    return false;
                }

                continue;
            }

            if (tag != extensions)
            {
                tbs.ReadEncodedValue();
                continue;
            }

            var wrapper = tbs.ReadSequence(extensions);
            var list = wrapper.ReadSequence();
            wrapper.ThrowIfNotEmpty();
            while (list.HasData)
            {
                var extension = list.ReadSequence();
                extension.ReadObjectIdentifier();
                if (extension.PeekTag() == Asn1Tag.Boolean
                    && !extension.ReadBoolean())
                {
                    return false;
                }

                if (!extension.TryReadPrimitiveOctetString(out var content))
                {
                    return false;
                }

                var embedded = new AsnReader(content, AsnEncodingRules.DER);
                var value = embedded.ReadEncodedValue();
                embedded.ThrowIfNotEmpty();
                if (!HasCanonicalContents(new AsnReader(value, AsnEncodingRules.DER)))
                {
                    return false;
                }

                extension.ThrowIfNotEmpty();
            }
        }

        return true;
    }

    private static bool HasCanonicalContents(
        AsnReader root
    )
    {
        Stack<AsnReader> pending = [];
        pending.Push(root);
        while (pending.TryPeek(out var reader))
        {
            if (!reader.HasData)
            {
                pending.Pop();
                continue;
            }

            var tag = reader.PeekTag();
            if (tag.TagClass != TagClass.Universal)
            {
                if (tag.IsConstructed)
                {
                    pending.Push(reader.ReadSequence(tag));
                }
                else
                {
                    reader.ReadEncodedValue();
                }

                continue;
            }

            var type = (UniversalTagNumber)tag.TagValue;
            switch (type)
            {
                case UniversalTagNumber.Sequence: pending.Push(reader.ReadSequence()); break;
                case UniversalTagNumber.SetOf:
                    var set = reader.ReadSetOf(skipSortOrderValidation: true);
                    if (!OrderedSet(set.Clone()))
                    {
                        return false;
                    }

                    pending.Push(set);
                    break;
                case UniversalTagNumber.External:
                case UniversalTagNumber.Embedded:
                case UniversalTagNumber.UnrestrictedCharacterString:
                    if (!tag.IsConstructed)
                    {
                        return false;
                    }

                    pending.Push(new AsnReader(reader.PeekContentBytes(), AsnEncodingRules.DER));
                    reader.ReadEncodedValue();
                    break;
                case UniversalTagNumber.Boolean: reader.ReadBoolean(); break;
                case UniversalTagNumber.Integer: reader.ReadIntegerBytes(); break;
                case UniversalTagNumber.Enumerated: reader.ReadEnumeratedBytes(); break;
                case UniversalTagNumber.Null: reader.ReadNull(); break;
                case UniversalTagNumber.ObjectIdentifier: reader.ReadObjectIdentifier(); break;
                case UniversalTagNumber.BitString:
                    if (!reader.TryReadPrimitiveBitString(out _, out _))
                    {
                        return false;
                    }

                    break;
                case UniversalTagNumber.OctetString:
                    if (!reader.TryReadPrimitiveOctetString(out _))
                    {
                        return false;
                    }

                    break;
                case UniversalTagNumber.UtcTime: reader.ReadUtcTime(); break;
                case UniversalTagNumber.GeneralizedTime: reader.ReadGeneralizedTime(); break;
                case UniversalTagNumber.UTF8String:
                case UniversalTagNumber.PrintableString:
                case UniversalTagNumber.IA5String:
                case UniversalTagNumber.BMPString:
                case UniversalTagNumber.NumericString:
                case UniversalTagNumber.VisibleString:
                    reader.ReadCharacterString(type);
                    break;
                case UniversalTagNumber.EndOfContents:
                    return false;

                // WHY: Each other universal tag holds one primitive value that the walk only has to skip. An unnamed
                // tag number reaches the default label and is skipped the same way.
                case UniversalTagNumber.ObjectDescriptor:
                case UniversalTagNumber.Real:
                case UniversalTagNumber.RelativeObjectIdentifier:
                case UniversalTagNumber.Time:
                case UniversalTagNumber.TeletexString:
                case UniversalTagNumber.VideotexString:
                case UniversalTagNumber.GraphicString:
                case UniversalTagNumber.GeneralString:
                case UniversalTagNumber.UniversalString:
                case UniversalTagNumber.Date:
                case UniversalTagNumber.TimeOfDay:
                case UniversalTagNumber.DateTime:
                case UniversalTagNumber.Duration:
                case UniversalTagNumber.ObjectIdentifierIRI:
                case UniversalTagNumber.RelativeObjectIdentifierIRI:
                default:
                    if (tag.IsConstructed)
                    {
                        return false;
                    }

                    reader.ReadEncodedValue();
                    break;
            }
        }

        return true;
    }

    private static bool OrderedSet(
        AsnReader set
    )
    {
        if (!set.HasData)
        {
            return true;
        }

        // WHY: Untyped DER has the same universal tag for SET (tag order) and SET OF (encoded-octet order).
        var tag = set.PeekTag();
        var previous = set.ReadEncodedValue();
        var setOrder = true;
        var setOfOrder = true;
        while (set.HasData)
        {
            var nextTag = set.PeekTag();
            var next = set.ReadEncodedValue();
            setOrder &= tag.TagClass < nextTag.TagClass
                || (tag.TagClass == nextTag.TagClass && tag.TagValue < nextTag.TagValue);

            setOfOrder &= previous.Span.SequenceCompareTo(next.Span) <= 0;
            if (!setOrder
                && !setOfOrder)
            {
                return false;
            }

            previous = next;
            tag = nextTag;
        }

        return true;
    }
}
