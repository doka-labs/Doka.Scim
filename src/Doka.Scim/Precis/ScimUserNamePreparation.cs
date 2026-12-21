namespace Doka.Scim;

/// <summary>Prepares userName comparison keys with RFC 8265 and Unicode 18.0 data.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimUserNamePreparation : IScimUserNamePreparation
{
    /// <inheritdoc />
    public string GetComparisonKey(
        string value
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0
            || value[0] == ' '
            || value[^1] == ' ')
        {
            throw InvalidName();
        }

        var result = new StringBuilder(value.Length);
        var start = 0;
        while (start < value.Length)
        {
            var end = value.IndexOf(' ', start);
            end = end < 0
                ? value.Length
                : end;

            AppendTransformed(value.AsSpan(start, end - start), result, true);
            start = end;
            while (start < value.Length
                && value[start] == ' ')
            {
                start++;
            }

            result.Append(' ', start - end);
        }

        return result.ToString();
    }

    /// <inheritdoc />
    public string GetFragmentComparisonKey(
        string value
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        var result = new StringBuilder(value.Length);
        AppendTransformed(value.AsSpan(), result, false);

        return result.ToString();
    }

    private static void AppendTransformed(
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
                    throw InvalidName();
                }

                output.Append(char.ToLowerInvariant(character));
            }

            return;
        }

        var data = PrecisUnicodeData.Instance;
        var mapped = new List<int>(input.Length);
        while (!input.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(input, out var rune, out var consumed) != OperationStatus.Done)
            {
                throw InvalidName();
            }

            mapped.Add(data.MapWidth(rune.Value));
            input = input[consumed..];
        }

        if (fullUserpart)
        {
            PrecisIdentifier.Validate(mapped, data);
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
        if (fullUserpart)
        {
            PrecisIdentifier.ValidateBidi(normalized, data);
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

    // WHY: The exception names the value argument of the public preparation entry points; the shared helpers
    // that detect the failure do not carry that parameter.
    // ReSharper disable once NotResolvedInText
    internal static ArgumentException InvalidName() => new("Invalid Unicode userName.", "value");
}
