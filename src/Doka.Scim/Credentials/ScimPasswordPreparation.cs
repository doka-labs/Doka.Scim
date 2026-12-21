namespace Doka.Scim;

/// <summary>Prepares case-sensitive OpaqueString credentials under RFC 7613 and RFC 8265 using Unicode 18.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimPasswordPreparation
{
    private readonly bool _useQualifiedHostNormalization;

    /// <summary>Selects pinned managed normalization or the explicitly enabled, bounded host route.</summary>
    public ScimPasswordPreparation(
        bool useQualifiedHostNormalization = false
    )
    {
        _useQualifiedHostNormalization = useQualifiedHostNormalization;
    }

    /// <summary>Prepares an existing credential comparison without imposing a new assignment policy.</summary>
    public ScimPreparedPassword PrepareForComparison(
        ReadOnlySpan<char> value
    ) => Prepare(value, 1, int.MaxValue);

    /// <summary>Prepares an assignment and checks its length in Unicode scalars after NFC.</summary>
    /// <remarks>
    ///     Blocklist, context and host policies are applied separately before any assignment is committed.
    /// </remarks>
    public ScimPreparedPassword PrepareForAssignment(
        ReadOnlySpan<char> value,
        int minimumCodePoints = 15,
        int maximumCodePoints = 1024
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumCodePoints);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCodePoints, minimumCodePoints);

        return Prepare(value, minimumCodePoints, maximumCodePoints);
    }

    private ScimPreparedPassword Prepare(
        ReadOnlySpan<char> value,
        int minimum,
        int maximum
    )
    {
        // WHY: Unicode 18 decomposes an NFC scalar into at most four NFD scalars. Each input scalar contributes
        // at least one, including mapped spaces. Two UTF-16 units per scalar gives a safe rejection bound.
        if (value.IsEmpty
            || value.Length > 8L * maximum)
        {
            throw InvalidValue();
        }

        if (Ascii.IsValid(value))
        {
            return PrepareAscii(value, minimum, maximum);
        }

        var data = PrecisUnicodeData.Instance;
        var mapped = new List<int>(value.Length);
        List<int>? normalized = null;
        try
        {
            MapSpaces(value, data, mapped, maximum);
            normalized = _useQualifiedHostNormalization
                ? ScimPasswordHostNormalization.TryNormalize(value)
                : null;

            normalized ??= new PrecisNormalizer(data).Normalize(mapped);
            if (normalized.Count < minimum
                || normalized.Count > maximum)
            {
                throw InvalidValue();
            }

            PrecisIdentifier.Validate(normalized, data, freeform: true);

            return new ScimPreparedPassword(EncodeUtf8(normalized));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(mapped)));
            if (normalized is not null)
            {
                CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(normalized)));
            }
        }
    }

    /// <summary>Checks a printable ASCII password, which needs neither mapping nor normalization.</summary>
    private static ScimPreparedPassword PrepareAscii(
        ReadOnlySpan<char> value,
        int minimum,
        int maximum
    )
    {
        if (value.Length < minimum
            || value.Length > maximum
            || value.ContainsAnyExceptInRange(' ', '~'))
        {
            throw InvalidValue();
        }

        var bytes = new byte[value.Length];
        Ascii.FromUtf16(value, bytes, out _);

        return new ScimPreparedPassword(bytes);
    }

    /// <summary>Decodes the UTF-16 input into scalars and maps every space character to U+0020.</summary>
    private static void MapSpaces(
        ReadOnlySpan<char> value,
        PrecisUnicodeData data,
        List<int> mapped,
        int maximum
    )
    {
        var input = value;
        while (!input.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(input, out var rune, out var consumed) != OperationStatus.Done)
            {
                throw InvalidValue();
            }

            mapped.Add(
                data.Properties(rune.Value)
                    .IsSpace
                    ? 0x20
                    : rune.Value);

            if (mapped.Count > 4L * maximum)
            {
                throw InvalidValue();
            }

            input = input[consumed..];
        }
    }

    /// <summary>Encodes the normalized scalars as UTF-8.</summary>
    private static byte[] EncodeUtf8(
        List<int> normalized
    )
    {
        var length = 0;

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < normalized.Count; i++)
        {
            var scalar = normalized[i];
            length = checked(length + new Rune(scalar).Utf8SequenceLength);
        }

        var bytes = new byte[length];
        var offset = 0;

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < normalized.Count; i++)
        {
            var scalar = normalized[i];
            offset += new Rune(scalar).EncodeToUtf8(bytes.AsSpan(offset));
        }

        return bytes;
    }

    private static ArgumentException InvalidValue() => new("Invalid password profile or length.");
}
