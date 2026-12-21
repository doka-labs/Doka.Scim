namespace Doka.Scim;

internal static class PrecisIdentifier
{
    internal static void Validate(
        List<int> part,
        PrecisUnicodeData data,
        bool freeform = false
    )
    {
        var japanese = false;
        var arabicDigits = false;
        var easternDigits = false;

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < part.Count; i++)
        {
            var scalar = part[i];
            var properties = data.Properties(scalar);
            if ((freeform
                    ? properties.FreeformDisposition
                    : properties.Disposition)
                == 0)
            {
                throw InvalidValue(freeform);
            }

            japanese |= properties.Script is "Hiragana" or "Katakana" or "Han";
            arabicDigits |= scalar is >= 0x660 and <= 0x669;
            easternDigits |= scalar is >= 0x6F0 and <= 0x6F9;
        }

        for (var i = 0; i < part.Count; i++)
        {
            if (data.Properties(part[i])
                    .Disposition
                != 2)
            {
                continue;
            }

            var valid = part[i] switch
            {
                0x00B7 => i > 0 && i + 1 < part.Count && part[i - 1] == 'l' && part[i + 1] == 'l',
                0x0375 => i + 1 < part.Count
                    && data.Properties(part[i + 1])
                        .Script
                    == "Greek",
                0x05F3 or 0x05F4 => i > 0
                    && data.Properties(part[i - 1])
                        .Script
                    == "Hebrew",
                0x30FB => japanese,
                >= 0x0660 and <= 0x0669 => !easternDigits,
                >= 0x06F0 and <= 0x06F9 => !arabicDigits,
                0x200D => i > 0 && data.CombiningClass(part[i - 1]) == 9,
                0x200C => (i > 0 && data.CombiningClass(part[i - 1]) == 9) || JoinsLetters(part, i, data),
                _ => false,
            };

            if (!valid)
            {
                throw InvalidValue(freeform);
            }
        }
    }

    private static ArgumentException InvalidValue(
        bool freeform
    ) => freeform
        ? new ArgumentException("Invalid password profile value.")
        : ScimUserNamePreparation.InvalidName();

    private static bool JoinsLetters(
        List<int> part,
        int index,
        PrecisUnicodeData data
    )
    {
        var left = index - 1;
        while (left >= 0
            && data.Properties(part[left])
                .Joining
            == 'T')
        {
            left--;
        }

        var right = index + 1;
        while (right < part.Count
            && data.Properties(part[right])
                .Joining
            == 'T')
        {
            right++;
        }

        return left >= 0
            && right < part.Count
            && data.Properties(part[left])
                .Joining is 'L' or 'D'
            && data.Properties(part[right])
                .Joining is 'R' or 'D';
    }

    internal static void ValidateBidi(
        List<int> part,
        PrecisUnicodeData data
    )
    {
        var rtl = false;
        var europeanNumber = false;
        var arabicNumber = false;
        var validClasses = true;
        var last = "";

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < part.Count; i++)
        {
            var scalar = part[i];
            var bidi = data.Properties(scalar)
                .Bidi;

            rtl |= bidi is "R" or "AL" or "AN";
            europeanNumber |= bidi == "EN";
            arabicNumber |= bidi == "AN";
            validClasses &= bidi is "R" or "AL" or "AN" or "EN" or "ES" or "CS" or "ET" or "ON" or "BN" or "NSM";
            if (bidi != "NSM")
            {
                last = bidi;
            }
        }

        if (rtl
            && (!validClasses
                || (arabicNumber && europeanNumber)
                || data.Properties(part[0])
                    .Bidi is not ("R" or "AL")
                || last is not ("R" or "AL" or "EN" or "AN")))
        {
            throw ScimUserNamePreparation.InvalidName();
        }
    }
}
