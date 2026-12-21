namespace Doka.Scim.Protocol.Filters;

internal readonly record struct ScimNumericComparison
{
    internal ScimNumericComparison(
        string number
    )
    {
        var mantissa = number.AsSpan();
        var exponentAt = mantissa.IndexOfAny('e', 'E');
        var exponent = exponentAt < 0
            ? default
            : mantissa[(exponentAt + 1)..];

        if (exponentAt >= 0)
        {
            mantissa = mantissa[..exponentAt];
        }

        var negative = mantissa[0] == '-';
        if (negative)
        {
            mantissa = mantissa[1..];
        }

        var point = mantissa.IndexOf('.');
        var digits = point switch
        {
            >= 0 => string.Concat(mantissa[..point], mantissa[(point + 1)..]),
            _ when mantissa.Length == number.Length => number,
            _ => mantissa.ToString(),
        };

        var leading = digits
            .AsSpan()
            .IndexOfAnyExcept('0');

        Digits = leading < 0
            ? string.Empty
            : digits[leading..]
                .TrimEnd('0');

        Sign = leading switch
        {
            < 0 => 0,
            _ when negative => -1,
            _ => 1,
        };

        var integerDigits = point < 0
            ? mantissa.Length
            : point;

        Order = leading < 0
            ? "0"
            : ScimDecimalInteger.Add(exponent, integerDigits - leading - 1);
    }

    internal int Sign { get; }
    internal string Order { get; }
    internal string Digits { get; }

    internal int CompareTo(
        ScimNumericComparison other
    )
    {
        if (Sign == 0
            || Sign != other.Sign)
        {
            return Sign.CompareTo(other.Sign);
        }

        var magnitude = CompareOrder(Order, other.Order);

        return Sign
            * Math.Sign(
                magnitude == 0
                    ? string.CompareOrdinal(Digits, other.Digits)
                    : magnitude);
    }

    private static int CompareOrder(
        string left,
        string right
    )
    {
        var negative = left[0] == '-';
        if (negative != (right[0] == '-'))
        {
            return negative
                ? -1
                : 1;
        }

        var length = left.Length.CompareTo(right.Length);

        return (negative
                ? -1
                : 1)
            * Math.Sign(
                length == 0
                    ? string.CompareOrdinal(left, right)
                    : length);
    }
}
