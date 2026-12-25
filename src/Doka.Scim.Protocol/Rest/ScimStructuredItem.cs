namespace Doka.Scim.Protocol.Rest;

/// <summary>Parses an Item Structured Field of RFC 9651 section 4.2 and reports whether it is a String.</summary>
/// <remarks>
///     The parameters of the item are parsed for their syntax and then ignored. Field lines are combined with a comma
///     first (RFC 9651 section 4.2), so more than one line is no single item.
/// </remarks>
internal sealed class ScimStructuredItem
{
    private readonly string _input;
    private int _position;

    private ScimStructuredItem(
        string input
    )
    {
        _input = input;
    }

    private bool AtEnd => _position >= _input.Length;
    private char Next => _input[_position];

    /// <summary>Parses the field lines as one item; returns its kind and, for a String, its value.</summary>
    internal static Kind Parse(
        IReadOnlyList<string> lines,
        out string text
    )
    {
        var parser = new ScimStructuredItem(string.Join(", ", lines));
        text = string.Empty;
        if (parser._input.Any(character => character > (char)0x7F))
        {
            return Kind.Invalid;
        }

        parser.SkipSpaces();
        var kind = parser.BareItem(out text);
        if (kind == Kind.Invalid
            || !parser.Parameters())
        {
            return Kind.Invalid;
        }

        parser.SkipSpaces();

        return parser.AtEnd
            ? kind
            : Kind.Invalid;
    }

    private void SkipSpaces()
    {
        while (!AtEnd
            && Next == ' ')
        {
            _position++;
        }
    }

    /// <summary>Parses a bare item (RFC 9651 section 4.2.3.1).</summary>
    private Kind BareItem(
        out string text
    )
    {
        text = string.Empty;
        if (AtEnd)
        {
            return Kind.Invalid;
        }

        if (Next == '"')
        {
            return String(out text)
                ? Kind.String
                : Kind.Invalid;
        }

        var valid = Next switch
        {
            '-' or >= '0' and <= '9' => Number(out _),
            '*' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' => Token(),
            ':' => ByteSequence(),
            '?' => Boolean(),
            '@' => Date(),
            '%' => DisplayString(),
            _ => false,
        };

        return valid
            ? Kind.Other
            : Kind.Invalid;
    }

    /// <summary>Parses the parameters after the bare item (RFC 9651 section 4.2.3.2).</summary>
    private bool Parameters()
    {
        while (!AtEnd
            && Next == ';')
        {
            _position++;
            SkipSpaces();
            if (!Key())
            {
                return false;
            }

            if (!AtEnd
                && Next == '=')
            {
                _position++;
                if (BareItem(out _) == Kind.Invalid)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Parses a parameter key (RFC 9651 section 4.2.3.3).</summary>
    private bool Key()
    {
        if (AtEnd || Next is not ('*' or >= 'a' and <= 'z'))
        {
            return false;
        }

        while (!AtEnd
            && Next is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or '.' or '*')
        {
            _position++;
        }

        return true;
    }

    /// <summary>Parses an Integer or a Decimal (RFC 9651 section 4.2.4) and reports whether it is a Decimal.</summary>
    private bool Number(
        out bool isDecimal
    )
    {
        isDecimal = false;
        if (Next == '-')
        {
            _position++;
        }

        if (AtEnd || !char.IsAsciiDigit(Next))
        {
            return false;
        }

        var digits = 0;
        var fraction = -1;
        while (!AtEnd)
        {
            var character = Next;
            if (char.IsAsciiDigit(character))
            {
                digits++;
                fraction = fraction >= 0
                    ? fraction + 1
                    : fraction;
            }
            else if (character == '.'
                && !isDecimal)
            {
                if (digits > 12)
                {
                    return false;
                }

                isDecimal = true;
                fraction = 0;
            }
            else
            {
                break;
            }

            _position++;
            if (digits > 15)
            {
                return false;
            }
        }

        return !isDecimal || fraction is >= 1 and <= 3;
    }

    /// <summary>Parses a String (RFC 9651 section 4.2.5).</summary>
    private bool String(
        out string text
    )
    {
        text = string.Empty;
        _position++;
        var value = new StringBuilder();
        while (!AtEnd)
        {
            var character = _input[_position++];
            if (character == '\\')
            {
                if (AtEnd || Next is not ('"' or '\\'))
                {
                    return false;
                }

                value.Append(_input[_position++]);
            }
            else if (character == '"')
            {
                text = value.ToString();

                return true;
            }
            else if (character is < ' ' or > '~')
            {
                return false;
            }
            else
            {
                value.Append(character);
            }
        }

        return false;
    }

    /// <summary>Parses a Token (RFC 9651 section 4.2.6).</summary>
    private bool Token()
    {
        _position++;
        while (!AtEnd
            && (char.IsAsciiLetterOrDigit(Next) || "!#$%&'*+-.^_`|~:/".Contains(Next, StringComparison.Ordinal)))
        {
            _position++;
        }

        return true;
    }

    /// <summary>
    ///     Parses a Byte Sequence (RFC 9651 section 4.2.7): its content must decode as base64, with the padding
    ///     synthesized where it is missing.
    /// </summary>
    private bool ByteSequence()
    {
        _position++;
        var end = _input.IndexOf(':', _position);
        if (end < 0)
        {
            return false;
        }

        var content = _input[_position..end];
        _position = end + 1;
        if (content.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('+' or '/' or '=')))
        {
            return false;
        }

        var padded = content.PadRight(content.Length + (4 - content.Length % 4) % 4, '=');

        return Convert.TryFromBase64String(padded, new byte[padded.Length / 4 * 3], out _);
    }

    /// <summary>Parses a Boolean (RFC 9651 section 4.2.8).</summary>
    private bool Boolean()
    {
        _position++;
        if (AtEnd || Next is not ('0' or '1'))
        {
            return false;
        }

        _position++;

        return true;
    }

    /// <summary>Parses a Date (RFC 9651 section 4.2.9), whose number must be an Integer.</summary>
    private bool Date()
    {
        _position++;

        return !AtEnd && Number(out var isDecimal) && !isDecimal;
    }

    /// <summary>Parses a Display String (RFC 9651 section 4.2.10), whose bytes must be UTF-8.</summary>
    private bool DisplayString()
    {
        _position++;
        if (AtEnd || Next != '"')
        {
            return false;
        }

        _position++;
        List<byte> bytes = [];
        while (!AtEnd)
        {
            var character = _input[_position++];
            if (character is < ' ' or > '~')
            {
                return false;
            }

            if (character == '"')
            {
                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                return Utf8.IsValid(bytes.ToArray());
            }

            if (character != '%')
            {
                bytes.Add((byte)character);
                continue;
            }

            if (_position + 2 > _input.Length
                || !IsLowerHex(_input[_position])
                || !IsLowerHex(_input[_position + 1]))
            {
                return false;
            }

            bytes.Add(
                byte.Parse(_input.AsSpan(_position, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));

            _position += 2;
        }

        return false;
    }

    private static bool IsLowerHex(
        char character
    ) => character is >= '0' and <= '9' or >= 'a' and <= 'f';

    /// <summary>The kind of a parsed item.</summary>
    internal enum Kind
    {
        /// <summary>The field is no valid item.</summary>
        Invalid,

        /// <summary>The field is a valid item of a type other than String.</summary>
        Other,

        /// <summary>The field is a valid String item.</summary>
        String,
    }
}
