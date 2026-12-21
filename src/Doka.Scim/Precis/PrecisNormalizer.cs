namespace Doka.Scim;

internal sealed class PrecisNormalizer
{
    private const int HangulBase = 0xAC00;
    private const int LeadingBase = 0x1100;
    private const int VowelBase = 0x1161;
    private const int TrailingBase = 0x11A7;
    private const int LeadingCount = 19;
    private const int VowelCount = 21;
    private const int TrailingCount = 28;
    private const int SyllablesPerLeading = VowelCount * TrailingCount;
    private const int SyllableCount = LeadingCount * SyllablesPerLeading;
    private readonly IScimNormalizationData _tables;

    public PrecisNormalizer(
        IScimNormalizationData tables
    )
    {
        _tables = tables;
    }

    internal List<int> Normalize(
        List<int> input
    )
    {
        var decomposed = DecomposeAndOrder(input);
        try
        {
            return Compose(decomposed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(decomposed)));
        }
    }

    internal List<int> DecomposeAndOrder(
        List<int> input
    )
    {
        var decomposed = new List<int>(input.Count);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < input.Count; i++)
        {
            var scalar = input[i];
            Decompose(scalar, decomposed);
        }

        OrderCombiningRuns(decomposed);

        return decomposed;
    }

    private void Decompose(
        int codePoint,
        List<int> output
    )
    {
        var syllableIndex = codePoint - HangulBase;

        if ((uint)syllableIndex < SyllableCount)
        {
            output.Add(LeadingBase + syllableIndex / SyllablesPerLeading);
            output.Add(VowelBase + syllableIndex % SyllablesPerLeading / TrailingCount);
            var trailingIndex = syllableIndex % TrailingCount;

            if (trailingIndex > 0)
            {
                output.Add(TrailingBase + trailingIndex);
            }

            return;
        }

        if (_tables.Decomposition(codePoint, out var mapping))
        {
            foreach (var component in mapping)
            {
                Decompose(component, output);
            }

            return;
        }

        output.Add(codePoint);
    }

    private void OrderCombiningRuns(
        List<int> value
    )
    {
        Span<int> positions = stackalloc int[256];
        int[] buffer = [];
        var start = 0;
        while (start < value.Count)
        {
            if (_tables.CombiningClass(value[start]) is 0)
            {
                start++;
                continue;
            }

            var end = start;
            byte previousClass = 0;
            var ordered = true;
            while (end < value.Count)
            {
                var currentClass = _tables.CombiningClass(value[end]);
                if (currentClass is 0)
                {
                    break;
                }

                ordered &= previousClass <= currentClass;
                previousClass = currentClass;
                end++;
            }

            if (!ordered)
            {
                positions.Clear();
                for (var index = start; index < end; index++)
                {
                    positions[_tables.CombiningClass(value[index])]++;
                }

                var offset = 0;
                for (var combiningClass = 1; combiningClass < positions.Length; combiningClass++)
                {
                    var count = positions[combiningClass];
                    positions[combiningClass] = offset;
                    offset += count;
                }

                var length = end - start;
                if (buffer.Length < length)
                {
                    CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer.AsSpan()));
                    buffer = new int[length];
                }

                // WHY: Forward placement preserves the input order within each combining class.
                for (var index = start; index < end; index++)
                {
                    var cp = value[index];
                    buffer[positions[_tables.CombiningClass(cp)]++] = cp;
                }

                for (var index = 0; index < length; index++)
                {
                    value[start + index] = buffer[index];
                }
            }

            start = end;
        }

        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer.AsSpan()));
    }

    private List<int> Compose(
        List<int> decomposed
    )
    {
        if (decomposed.Count is 0)
        {
            return decomposed;
        }

        List<int> output = new(decomposed.Count) { decomposed[0] };
        var starterPosition = _tables.CombiningClass(decomposed[0]) is 0
            ? 0
            : -1;

        var previousClass = _tables.CombiningClass(decomposed[0]);

        for (var index = 1; index < decomposed.Count; index++)
        {
            var current = decomposed[index];
            var currentClass = _tables.CombiningClass(current);

            if (starterPosition >= 0
                && (previousClass is 0 || previousClass < currentClass)
                && TryCompose(output[starterPosition], current, out var composite))
            {
                output[starterPosition] = composite;
                continue;
            }

            if (currentClass is 0)
            {
                starterPosition = output.Count;
            }

            previousClass = currentClass;
            output.Add(current);
        }

        return output;
    }

    private bool TryCompose(
        int first,
        int second,
        out int composite
    )
    {
        var leadingIndex = first - LeadingBase;
        var vowelIndex = second - VowelBase;

        if ((uint)leadingIndex < LeadingCount
            && (uint)vowelIndex < VowelCount)
        {
            composite = HangulBase + (leadingIndex * VowelCount + vowelIndex) * TrailingCount;
            return true;
        }

        var syllableIndex = first - HangulBase;
        var trailingIndex = second - TrailingBase;

        if ((uint)syllableIndex < SyllableCount
            && syllableIndex % TrailingCount is 0
            && trailingIndex is > 0 and < TrailingCount)
        {
            composite = first + trailingIndex;
            return true;
        }

        return _tables.Composition(first, second, out composite);
    }
}
