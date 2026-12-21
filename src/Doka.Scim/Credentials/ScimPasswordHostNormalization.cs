namespace Doka.Scim;

internal static class ScimPasswordHostNormalization
{
    internal static List<int>? TryNormalize(
        ReadOnlySpan<char> input
    )
    {
        // WHY: This finite composition rule can be checked in one pass. Each sequence starts with an ASCII
        // starter. Other marks, longer inputs and unsuitable globalization modes use pinned managed NFC.
        const int maximumUnits = 128;
        if (input.Length > maximumUnits)
        {
            return null;
        }

        Span<char> expected = stackalloc char[maximumUnits];
        Span<char> actual = stackalloc char[maximumUnits];
        try
        {
            var length = 0;
            for (var i = 0; i < input.Length; i++)
            {
                var unit = input[i];
                if (unit is < ' ' or > '~')
                {
                    return null;
                }

                if (unit is 'e' or 'E'
                    && i + 1 < input.Length
                    && input[i + 1] == (char)0x0301)
                {
                    i++;
                    unit = unit == 'e'
                        ? (char)0x00E9
                        : (char)0x00C9;
                }

                expected[length++] = unit;
            }

            if (!input.TryNormalize(actual, out var written)
                || !actual[..written]
                    .SequenceEqual(expected[..length]))
            {
                return null;
            }

            var result = new List<int>(written);
            foreach (var unit in actual[..written])
            {
                result.Add(unit);
            }

            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(expected));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(actual));
        }
    }
}
