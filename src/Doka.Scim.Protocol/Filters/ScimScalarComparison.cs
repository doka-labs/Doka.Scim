namespace Doka.Scim.Protocol.Filters;

internal sealed class ScimScalarComparison
{
    private readonly ScimReferenceComparison _references;
    private readonly ScimTextOrder _textOrder;
    private readonly IScimUserNamePreparation _userNames;

    public ScimScalarComparison(
        IScimUserNamePreparation userNames,
        ScimReferenceComparison references,
        ScimTextOrder textOrder
    )
    {
        _userNames = userNames;
        _references = references;
        _textOrder = textOrder;
    }

    internal Func<JsonElement, bool> Bind(
        ScimAttributeDefinition attribute,
        ScimFilterOperator operation,
        JsonElement literal,
        bool versionComparable,
        bool useUserNamePreparation
    )
    {
        if (IsIdentityAttribute(attribute, ScimAttributeNames.Password))
        {
            throw new InvalidOperationException(
                "SCIM password predicates require the authorized credential search service.");
        }

        if (operation == ScimFilterOperator.Present)
        {
            return IsPresent;
        }

        if (literal.ValueKind == JsonValueKind.Null)
        {
            return value => operation == ScimFilterOperator.Equal
                ? IsUnassigned(value)
                : !IsUnassigned(value);
        }

        var substring = operation is ScimFilterOperator.Contains
            or ScimFilterOperator.StartsWith
            or ScimFilterOperator.EndsWith;

        switch (attribute.Type)
        {
            case ScimAttributeType.Text:
                return BindText(attribute, operation, literal, substring, useUserNamePreparation);
            case ScimAttributeType.Reference:
                return BindReference(attribute, operation, literal, substring, versionComparable);
            case ScimAttributeType.Binary:
                {
                    if (!ScimBinaryValue.TryDecode(attribute, literal.GetString(), out var expected))
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.BadRequest,
                            ScimErrorKeywords.InvalidFilter,
                            "Invalid binary comparison literal.");
                    }

                    return value => ScimBinaryValue.TryDecode(attribute, value.GetString(), out var actual)
                        && CompareBytes(operation, actual, expected);
                }
            case ScimAttributeType.Boolean:
                {
                    var expected = literal.GetBoolean();

                    return value => Accepts(
                        operation,
                        value
                            .GetBoolean()
                            .CompareTo(expected));
                }
            case ScimAttributeType.WholeNumber:
            case ScimAttributeType.FractionalNumber:
                {
                    var expected = new ScimNumericComparison(literal.GetRawText());

                    return value => Accepts(
                        operation,
                        new ScimNumericComparison(value.GetRawText()).CompareTo(expected));
                }
            case ScimAttributeType.DateTime:
                {
                    var expected = new ScimTemporalComparison(literal.GetRequiredString());

                    return value => Accepts(
                        operation,
                        new ScimTemporalComparison(value.GetRequiredString()).CompareTo(expected));
                }
            case ScimAttributeType.Complex:
            default:
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidFilter,
                    "The attribute requires a scalar comparison.");
        }
    }

    private Func<JsonElement, bool> BindText(
        ScimAttributeDefinition attribute,
        ScimFilterOperator operation,
        JsonElement literal,
        bool substring,
        bool useUserNamePreparation
    )
    {
        bool TryKey(
            string value,
            bool isFragment,
            [NotNullWhen(true)] out string? key
        )
        {
            if (!useUserNamePreparation)
            {
                key = ScimStringComparison.GetKey(value, attribute.CaseExact == true);

                return true;
            }

            return isFragment
                ? _userNames.TryGetFragmentComparisonKey(value, out key)
                : _userNames.TryGetComparisonKey(value, out key);
        }

        if (!TryKey(literal.GetRequiredString(), substring, out var expected))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The comparison literal is invalid for this attribute.");
        }

        var order = attribute.CaseExact == true
            ? _textOrder
            : ScimTextOrder.UnicodeCollation;

        return value => TryKey(value.GetRequiredString(), false, out var actual)
            ? CompareText(operation, actual, expected, order)
            : throw new InvalidOperationException("The compared userName has no comparison key.");
    }

    private Func<JsonElement, bool> BindReference(
        ScimAttributeDefinition attribute,
        ScimFilterOperator operation,
        JsonElement literal,
        bool substring,
        bool versionComparable
    )
    {
        var expected = substring
            ? literal.GetRequiredString()
            : _references.GetKey(literal.GetRequiredString(), attribute, versionComparable);

        return value => CompareText(
            operation,
            substring
                ? value.GetRequiredString()
                : _references.GetKey(value.GetRequiredString(), attribute, versionComparable),
            expected,
            _textOrder);
    }

    /// <summary>Gets whether an attribute is the <c>userName</c> of the core User schema.</summary>
    internal static bool IsUserName(
        ScimAttributeDefinition attribute
    ) => IsIdentityAttribute(attribute, ScimAttributeNames.UserName);

    private static bool IsIdentityAttribute(
        ScimAttributeDefinition attribute,
        string name
    ) => ScimIdentitySchemas.User.TryGetAttribute(name, out var identityField)
        && ReferenceEquals(attribute, identityField);

    internal static bool IsUnassigned(
        JsonElement value
    ) => value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
        || (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0);

    internal static bool IsPresent(
        JsonElement value
    )
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined: return false;
            case JsonValueKind.String: return !value.ValueEquals(""u8);
            case JsonValueKind.Array or JsonValueKind.Object: break;
            default: return true;
        }

        // WHY: The element is already parsed. Preserve its accepted depth and syntax while scanning without buffering
        // siblings.
        var reader = new Utf8JsonReader(
            JsonMarshal.GetRawUtf8Value(value),
            new JsonReaderOptions
            {
                MaxDepth = int.MaxValue,
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.Number or JsonTokenType.False or JsonTokenType.True
                || (reader.TokenType == JsonTokenType.String && !reader.ValueSpan.IsEmpty))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CompareBytes(
        ScimFilterOperator operation,
        ReadOnlySpan<byte> actual,
        ReadOnlySpan<byte> expected
    ) => operation switch
    {
        ScimFilterOperator.Contains => actual.IndexOf(expected) >= 0,
        ScimFilterOperator.StartsWith => actual.StartsWith(expected),
        ScimFilterOperator.EndsWith => actual.EndsWith(expected),
        ScimFilterOperator.Equal => actual.SequenceEqual(expected),
        ScimFilterOperator.NotEqual => !actual.SequenceEqual(expected),

        // WHY: The filter binder rejects every other operator on a binary attribute before the comparison binds.
        ScimFilterOperator.Present
            or ScimFilterOperator.GreaterThan
            or ScimFilterOperator.GreaterThanOrEqual
            or ScimFilterOperator.LessThan
            or ScimFilterOperator.LessThanOrEqual => throw new InvalidOperationException(
                "Unsupported binary comparison."),
        _ => throw new InvalidOperationException("Unsupported binary comparison."),
    };

    private static bool CompareText(
        ScimFilterOperator operation,
        string actual,
        string expected,
        ScimTextOrder order
    ) => operation switch
    {
        ScimFilterOperator.Contains => actual.Contains(expected, StringComparison.Ordinal),
        ScimFilterOperator.StartsWith => actual.StartsWith(expected, StringComparison.Ordinal),
        ScimFilterOperator.EndsWith => actual.EndsWith(expected, StringComparison.Ordinal),
        ScimFilterOperator.Equal => string.Equals(actual, expected, StringComparison.Ordinal),
        ScimFilterOperator.NotEqual => !string.Equals(actual, expected, StringComparison.Ordinal),
        _ => Accepts(operation, ScimStringComparison.CompareKeys(actual, expected, order)),
    };

    private static bool Accepts(
        ScimFilterOperator operation,
        int? ordering
    ) => operation switch
    {
        ScimFilterOperator.Equal => ordering == 0,
        ScimFilterOperator.NotEqual => ordering != 0,
        ScimFilterOperator.LessThan => ordering < 0,
        ScimFilterOperator.GreaterThan => ordering > 0,
        ScimFilterOperator.LessThanOrEqual => ordering <= 0,
        ScimFilterOperator.GreaterThanOrEqual => ordering >= 0,
        ScimFilterOperator.Present
            or ScimFilterOperator.Contains
            or ScimFilterOperator.StartsWith
            or ScimFilterOperator.EndsWith => throw new InvalidOperationException("Unexpected comparison operator."),
        _ => throw new InvalidOperationException("Unexpected comparison operator."),
    };
}
