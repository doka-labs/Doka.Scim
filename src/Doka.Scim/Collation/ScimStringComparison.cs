namespace Doka.Scim;

/// <summary>Builds Unicode 18 comparison and sort keys for SCIM text attributes.</summary>
[PublicAPI]
public static class ScimStringComparison
{
    private static readonly Lazy<Dictionary<int, int[]>> s_fold = new(LoadFolds);

    /// <summary>Preserves case-exact scalar sequences or applies Unicode canonical caseless matching (D145).</summary>
    public static string GetKey(
        string text,
        bool caseExact
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        if (caseExact)
        {
            ValidateScalars(text);
            return text;
        }

        var key = GetCaselessScalars(Scalars(text));
        var result = new StringBuilder(text.Length);
        Span<char> buffer = stackalloc char[2];

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < key.Count; i++)
        {
            var scalar = key[i];
            var length = new Rune(scalar).EncodeToUtf16(buffer);
            result.Append(buffer[..length]);
        }

        return result.ToString();
    }

    internal static List<int> GetCaselessScalars(
        List<int> input
    )
    {
        var normalizer = new PrecisNormalizer(PrecisUnicodeData.Instance);
        var decomposed = normalizer.DecomposeAndOrder(input);
        var folded = new List<int>(decomposed.Count);
        try
        {
            // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
            // arrays or spans.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < decomposed.Count; i++)
            {
                var scalar = decomposed[i];
                if (s_fold.Value.TryGetValue(scalar, out var mapped))
                {
                    folded.AddRange(mapped);
                }
                else
                {
                    folded.Add(scalar);
                }
            }

            return normalizer.DecomposeAndOrder(folded);
        }
        finally
        {
            CollectionsMarshal
                .AsSpan(decomposed)
                .Clear();

            CollectionsMarshal
                .AsSpan(folded)
                .Clear();
        }
    }

    /// <summary>Compares prepared keys in tertiary DUCET order, then by NFD and original scalar sequences.</summary>
    public static int CompareKeys(
        string preparedLeft,
        string preparedRight
    )
    {
        ArgumentNullException.ThrowIfNull(preparedLeft);
        ArgumentNullException.ThrowIfNull(preparedRight);

        return GetSortKey(preparedLeft)
            .AsSpan()
            .SequenceCompareTo(GetSortKey(preparedRight));
    }

    /// <summary>
    ///     Encodes a prepared key for lexicographical unsigned-byte comparison in memory or a relational store.
    /// </summary>
    /// <remarks>
    ///     The encoding uses Unicode 18 DUCET, non-ignorable variable weights and forward levels.
    ///     Persisted keys belong to this version of the comparison contract.
    /// </remarks>
    public static byte[] GetSortKey(
        string preparedText
    )
    {
        ArgumentNullException.ThrowIfNull(preparedText);
        var scalars = Scalars(preparedText);
        var normalized = new PrecisNormalizer(PrecisUnicodeData.Instance).DecomposeAndOrder(scalars);
        var weights = ScimCollationTable.Instance.Map(normalized);
        var destination = new ArrayBufferWriter<byte>();
        for (var level = 0; level < 3; level++)
        {
            // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
            // arrays or spans.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < weights.Count; i++)
            {
                var element = weights[i];
                var weight = level switch
                {
                    0 => element.Primary,
                    1 => element.Secondary,
                    _ => element.Tertiary,
                };

                if (weight != 0)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(destination.GetSpan(2), weight);
                    destination.Advance(2);
                }
            }

            BinaryPrimitives.WriteUInt16BigEndian(destination.GetSpan(2), 0);
            destination.Advance(2);
        }

        AppendScalars(destination, normalized);
        destination
            .GetSpan(3)[..3]
            .Clear();

        destination.Advance(3);
        AppendScalars(destination, scalars);

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return destination.WrittenSpan.ToArray();
    }

    private static void AppendScalars(
        ArrayBufferWriter<byte> destination,
        List<int> scalars
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < scalars.Count; i++)
        {
            var scalar = scalars[i];
            var value = scalar + 1;
            var bytes = destination.GetSpan(3);
            bytes[0] = (byte)(value >> 16);
            bytes[1] = (byte)(value >> 8);
            bytes[2] = (byte)value;
            destination.Advance(3);
        }
    }

    private static void ValidateScalars(
        ReadOnlySpan<char> text
    )
    {
        while (!text.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(text, out _, out var consumed) != OperationStatus.Done)
            {
                throw new ArgumentException("Expected Unicode scalar values.", nameof(text));
            }

            text = text[consumed..];
        }
    }

    private static List<int> Scalars(
        ReadOnlySpan<char> text
    )
    {
        var result = new List<int>(text.Length);
        while (!text.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(text, out var rune, out var consumed) != OperationStatus.Done)
            {
                throw new ArgumentException("Expected Unicode scalar values.", nameof(text));
            }

            result.Add(rune.Value);
            text = text[consumed..];
        }

        return result;
    }

    private static Dictionary<int, int[]> LoadFolds()
    {
        using var stream =
            typeof(ScimStringComparison).Assembly.GetManifestResourceStream("Doka.Scim.Collation.Folds18.txt")
            ?? throw new InvalidDataException("Missing Unicode 18 case folds.");

        using var reader = new StreamReader(stream);
        Dictionary<int, int[]> folds = [];
        while (reader.ReadLine() is { } line)
        {
            if (!line.StartsWith('#'))
            {
                var fields = line.Split(' ');
                folds.Add(
                    int.Parse(fields[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    fields[1..]
                        .Select(field => int.Parse(field, NumberStyles.HexNumber, CultureInfo.InvariantCulture))

                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }
        }

        return folds;
    }
}
