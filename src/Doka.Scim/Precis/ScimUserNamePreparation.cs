namespace Doka.Scim;

/// <summary>Prepares userName comparison keys with RFC 8265 and Unicode 18.0 data.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimUserNamePreparation : IScimUserNamePreparation
{
    /// <inheritdoc />
    public bool TryGetComparisonKey(
        string value,
        [NotNullWhen(true)] out string? key
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        key = null;
        if (value.Length == 0
            || value[0] == ' '
            || value[^1] == ' ')
        {
            return false;
        }

        var result = new StringBuilder(value.Length);
        var start = 0;
        while (start < value.Length)
        {
            var end = value.IndexOf(' ', start);
            end = end < 0
                ? value.Length
                : end;

            if (!TryAppendTransformed(value.AsSpan(start, end - start), result, true))
            {
                return false;
            }

            start = end;
            while (start < value.Length
                && value[start] == ' ')
            {
                start++;
            }

            result.Append(' ', start - end);
        }

        key = result.ToString();

        return true;
    }

    /// <inheritdoc />
    public bool TryGetFragmentComparisonKey(
        string value,
        [NotNullWhen(true)] out string? key
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        var result = new StringBuilder(value.Length);
        key = TryAppendTransformed(value.AsSpan(), result, false)
            ? result.ToString()
            : null;

        return key is not null;
    }

    /// <summary>Validates an entire userName and returns its UsernameCaseMapped comparison key.</summary>
    /// <exception cref="ArgumentException">The value is no valid userName.</exception>
    public string GetComparisonKey(
        string value
    ) => TryGetComparisonKey(value, out var key)
        ? key
        : throw InvalidName();

    /// <summary>Transforms a well-formed Unicode substring operand using its own casing context.</summary>
    /// <exception cref="ArgumentException">The value is not well-formed.</exception>
    public string GetFragmentComparisonKey(
        string value
    ) => TryGetFragmentComparisonKey(value, out var key)
        ? key
        : throw InvalidName();

    private static bool TryAppendTransformed(
        ReadOnlySpan<char> input,
        StringBuilder output,
        bool fullUserpart
    )
    {
        if (Ascii.IsValid(input))
        {
            foreach (var character in input)
            {
                if (fullUserpart && character is < '!' or > '~')
                {
                    return false;
                }

                output.Append(char.ToLowerInvariant(character));
            }

            return true;
        }

        var data = PrecisUnicodeData.Instance;
        var mapped = new List<int>(input.Length);
        while (!input.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(input, out var rune, out var consumed) != OperationStatus.Done)
            {
                return false;
            }

            mapped.Add(data.MapWidth(rune.Value));
            input = input[consumed..];
        }

        if (fullUserpart && !PrecisIdentifier.IsValid(mapped, data))
        {
            return false;
        }

        var lower = new List<int>(mapped.Count);
        var precededByCased = false;
        for (var i = 0; i < mapped.Count; i++)
        {
            var scalar = mapped[i];
            if (scalar == 0x03A3
                && precededByCased
                && !FollowedByCased(mapped, i + 1, data))
            {
                lower.Add(0x03C2);
            }
            else
            {
                data.Lower(scalar, lower);
            }

            var properties = data.Properties(scalar);
            if (!properties.CaseIgnorable)
            {
                precededByCased = properties.Cased;
            }
        }

        var normalized = new PrecisNormalizer(data).Normalize(lower);
        if (fullUserpart && !PrecisIdentifier.SatisfiesBidiRule(normalized, data))
        {
            return false;
        }

        Span<char> buffer = stackalloc char[2];

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < normalized.Count; i++)
        {
            var scalar = normalized[i];
            var count = new Rune(scalar).EncodeToUtf16(buffer);
            output.Append(buffer[..count]);
        }

        return true;
    }

    private static bool FollowedByCased(
        List<int> mapped,
        int index,
        PrecisUnicodeData data
    )
    {
        for (; index < mapped.Count; index++)
        {
            var properties = data.Properties(mapped[index]);
            if (!properties.CaseIgnorable)
            {
                return properties.Cased;
            }
        }

        return false;
    }

    // WHY: The exception names the value argument of the public preparation entry points that throw it.
    // ReSharper disable once NotResolvedInText
    private static ArgumentException InvalidName() => new("Invalid Unicode userName.", "value");
}
