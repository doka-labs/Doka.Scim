using System.Text.Unicode;

namespace Doka.Scim.Protocol.Resources;

internal static class ScimJsonInput
{
    internal static int? NonnegativeLimit(
        JsonElement number
    )
    {
        if (number.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        if (number.TryGetInt32(out var value))
        {
            return value >= 0
                ? value
                : null;
        }

        var digits = JsonMarshal.GetRawUtf8Value(number);

        return digits.ContainsAnyExceptInRange((byte)'0', (byte)'9')
            ? null
            : int.MaxValue;
    }

    internal static bool TryParseArrayIndex(
        ReadOnlySpan<char> segment,
        out int index
    )
    {
        index = 0;

        return !segment.IsEmpty
            && (segment.Length == 1 || segment[0] != '0')
            && !segment.ContainsAnyExceptInRange('0', '9')
            && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    internal static ReadOnlyMemory<byte> WithoutPreamble(
        ReadOnlyMemory<byte> utf8
    )
    {
        if (!utf8.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            return utf8;
        }

        var content = utf8[Encoding.UTF8.Preamble.Length..];

        return content.Span.StartsWith(Encoding.UTF8.Preamble)
            ? throw Syntax()
            : content;
    }

    internal static JsonDocument Read(
        ReadOnlyMemory<byte> utf8,
        int maxDepth,
        [InstantHandle] ScimJsonTokenObserver? observe = null,
        [InstantHandle] Func<int, bool>? checkDuplicateAtDepth = null
    ) => ParseValidated(Validate(utf8, maxDepth, observe, checkDuplicateAtDepth), maxDepth);

    internal static ReadOnlyMemory<byte> Validate(
        ReadOnlyMemory<byte> utf8,
        int maxDepth,
        [InstantHandle] ScimJsonTokenObserver? observe,
        [InstantHandle] Func<int, bool>? checkDuplicateAtDepth
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDepth);
        utf8 = WithoutPreamble(utf8);

        ValidateTokens(utf8.Span, maxDepth, observe, checkDuplicateAtDepth);

        return utf8;
    }

    internal static JsonDocument ParseValidated(
        ReadOnlyMemory<byte> utf8,
        int maxDepth
    )
    {
        try
        {
            return JsonDocument.Parse(utf8, new JsonDocumentOptions { MaxDepth = maxDepth });
        }
        catch (JsonException)
        {
            throw Syntax();
        }
    }

    internal static JsonElement ValidateImportObject(
        JsonElement value,
        int maxDepth = int.MaxValue
    ) => ValidateImportValue(value, maxDepth, requireObject: true);

    internal static JsonElement ValidateImportValue(
        JsonElement value,
        int maxDepth = int.MaxValue,
        bool requireObject = false
    )
    {
        try
        {
            if (requireObject && value.ValueKind != JsonValueKind.Object)
            {
                throw Invalid();
            }

            if (value.ValueKind != JsonValueKind.Undefined)
            {
                ValidateTokens(value, maxDepth);
            }

            return value;
        }
        catch (ObjectDisposedException)
        {
            throw Invalid();
        }
    }

    internal static void ValidateTokens(
        JsonElement value,
        int maxDepth
    ) => ValidateTokens(JsonMarshal.GetRawUtf8Value(value), maxDepth, null, null);

    private static void ValidateTokens(
        ReadOnlySpan<byte> utf8,
        int maxDepth,
        [InstantHandle] ScimJsonTokenObserver? observe,
        [InstantHandle] Func<int, bool>? checkDuplicateAtDepth
    )
    {
        try
        {
            // WHY: Check tokens before materialization, including unknown and ignored subtrees.
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = int.MaxValue });
            var objects = new Stack<HashSet<string>?>();
            var duplicate = false;
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject
                    && reader.CurrentDepth >= maxDepth)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        null,
                        "JSON nesting exceeds the configured limit.");
                }

                observe?.Invoke(in reader);
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        objects.Push(null);
                        break;
                    case JsonTokenType.EndObject:
                        objects.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        if (checkDuplicateAtDepth is not null
                            && !checkDuplicateAtDepth(reader.CurrentDepth))
                        {
                            ValidateText(in reader);
                            break;
                        }

                        var keys = objects.Peek();
                        if (keys is null)
                        {
                            objects.Pop();
                            keys = new HashSet<string>(StringComparer.Ordinal);
                            objects.Push(keys);
                        }

                        if (!keys.Add(
                            reader.GetString()
                            ?? throw new InvalidOperationException("A property name token reads as a string.")))
                        {
                            duplicate = true;
                        }

                        break;
                    case JsonTokenType.String:
                        ValidateText(in reader);
                        break;
                    case JsonTokenType.None:
                    case JsonTokenType.StartArray:
                    case JsonTokenType.EndArray:
                    case JsonTokenType.Comment:
                    case JsonTokenType.Number:
                    case JsonTokenType.True:
                    case JsonTokenType.False:
                    case JsonTokenType.Null:
                    default:
                        break;
                }
            }

            if (duplicate)
            {
                throw Duplicate();
            }
        }
        catch (JsonException)
        {
            throw Syntax();
        }
        catch (InvalidOperationException)
        {
            throw Syntax();
        }
    }

    private static void ValidateText(
        in Utf8JsonReader reader
    )
    {
        if (!Utf8.IsValid(reader.ValueSpan)
            || (reader.ValueIsEscaped && !HasPairedSurrogates(reader.ValueSpan)))
        {
            throw Syntax();
        }
    }

    private static bool HasPairedSurrogates(
        ReadOnlySpan<byte> text
    )
    {
        // WHY: Utf8JsonReader already checked escape syntax and the four hex digits.
        // Inspect only escaped UTF-16 surrogates to avoid decoding ignored values into strings.
        int escape;
        while ((escape = text.IndexOf((byte)'\\')) >= 0)
        {
            text = text[(escape + 1)..];
            if (text[0] != (byte)'u')
            {
                text = text[1..];
                continue;
            }

            var digits = text.Slice(1, 4);
            text = text[5..];
            if (digits[0] is not ((byte)'d' or (byte)'D'))
            {
                continue;
            }

            var unit = ReadHexChar(digits);
            if (!char.IsSurrogate(unit))
            {
                continue;
            }

            if (!char.IsHighSurrogate(unit)
                || text.Length < 6
                || !text.StartsWith("\\u"u8)
                || !char.IsLowSurrogate(ReadHexChar(text.Slice(2, 4))))
            {
                return false;
            }

            text = text[6..];
        }

        return true;

        static char ReadHexChar(
            ReadOnlySpan<byte> digits
        ) => (char)ushort.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    }

    internal static long CountOperations(
        JsonElement envelope
    )
    {
        if (envelope.ValueKind != JsonValueKind.Object)
        {
            return 0;
        }

        long count = 0;
        foreach (var member in envelope.EnumerateObject())
        {
            if (member.Name.Equals(ScimMessageMembers.Operations, StringComparison.OrdinalIgnoreCase)
                && member.Value.ValueKind == JsonValueKind.Array)
            {
                count += member.Value.GetArrayLength();
            }
        }

        return count;
    }

    internal static ScimProtocolException Duplicate() => new(
        ScimHttpStatusCodes.BadRequest,
        null,
        "An object contains repeated member names.");

    internal static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The resource does not satisfy its schema.");

    private static ScimProtocolException Syntax() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidSyntax,
        "The request does not contain valid JSON.");
}
