namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimVersionOrder
{
    private const string Digits = "0123456789abcdef";
    private static readonly SearchValues<char> s_fragmentCharacters = SearchValues.Create("\".0123456789abcdef");
    private static readonly string s_minimum = ScimResourceVersion.Tag(new string('0', 64), new string('0', 64));

    private static readonly ushort[] s_digits = Digits
        .Select(Primary)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static readonly ushort s_quote = Primary('"');
    private static readonly ushort s_dot = Primary('.');

    internal static Expression Bind(
        ScimAttributeFilter atom,
        string literal,
        string collation,
        ParameterExpression row
    )
    {
        var op = atom.Operation;
        var boundary = literal;
        if (op is ScimFilterOperator.Contains or ScimFilterOperator.StartsWith or ScimFilterOperator.EndsWith)
        {
            if (literal.Length > 131
                || literal
                    .AsSpan()
                    .ContainsAnyExcept(s_fragmentCharacters))
            {
                return Expression.Constant(false);
            }

            if (literal.Length == 0)
            {
                return Expression.Constant(true);
            }
        }
        else if (!ScimSearchMetadata.IsVersionTag(literal))
        {
            var lower = op is ScimFilterOperator.LessThan or ScimFilterOperator.LessThanOrEqual;
            var first = LowerBound(literal);
            if (first is null)
            {
                return Expression.Constant(lower);
            }

            if (first == s_minimum)
            {
                return Expression.Constant(!lower);
            }

            boundary = first;
            op = lower
                ? ScimFilterOperator.LessThan
                : ScimFilterOperator.GreaterThanOrEqual;
        }

        return Expression.Invoke(
            ScimSqlStringComparison.Bind(op, boundary, collation),
            Expression.Property(row, nameof(ScimSearchRow.WireVersion)));
    }

    internal static string? LowerBound(
        string literal
    )
    {
        // WHY: The pinned DUCET table assigns each wire character one distinct primary weight
        // and contains no contractions over this alphabet. A literal may have any number of weights.
        var expected = ScimStringComparison.GetSortKey(literal);
        var candidate = s_minimum.ToCharArray();
        for (var index = 0; index < candidate.Length; index++)
        {
            var weight = BinaryPrimitives.ReadUInt16BigEndian(expected.AsSpan(index * 2));
            if (candidate[index] == '0')
            {
                var digit = Array.BinarySearch(s_digits, weight);
                if (digit >= 0)
                {
                    candidate[index] = Digits[digit];
                    continue;
                }

                var next = ~digit;
                if (next == Digits.Length)
                {
                    return Successor(candidate, index - 1);
                }

                candidate[index] = Digits[next];

                return new string(candidate);
            }

            var fixedWeight = candidate[index] == '"'
                ? s_quote
                : s_dot;

            if (fixedWeight > weight)
            {
                return new string(candidate);
            }

            if (fixedWeight < weight)
            {
                return Successor(candidate, index - 1);
            }
        }

        // WHY: At most one valid tag shares this primary prefix. Resolve extra primary weights,
        // tertiary distinctions, normalization and the original scalar tie breaker together.
        var tag = new string(candidate);

        return ScimStringComparison
                .GetSortKey(tag)
                .AsSpan()
                .SequenceCompareTo(expected)
            >= 0
                ? tag
                : Successor(candidate, candidate.Length - 1);
    }

    private static string? Successor(
        char[] candidate,
        int index
    )
    {
        for (; index >= 0; index--)
        {
            var value = Digits.IndexOf(candidate[index], StringComparison.Ordinal);
            if (value < 0)
            {
                continue;
            }

            if (value == Digits.Length - 1)
            {
                candidate[index] = '0';
                continue;
            }

            candidate[index] = Digits[value + 1];

            return new string(candidate);
        }

        return null;
    }

    private static ushort Primary(
        char value
    )
    {
        var key = ScimStringComparison.GetSortKey(value.ToString());
        var weight = BinaryPrimitives.ReadUInt16BigEndian(key);
        if (weight == 0
            || BinaryPrimitives.ReadUInt16BigEndian(key.AsSpan(2)) != 0)
        {
            throw new InvalidOperationException("The collation does not support fixed-weight version keys.");
        }

        return weight;
    }
}
