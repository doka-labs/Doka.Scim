namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimVersionOrder
{
    private const string DigitCharacters = "0123456789abcdef";
    private static readonly SearchValues<char> s_fragmentCharacters = SearchValues.Create("\".0123456789abcdef");
    private static readonly string s_minimum = ScimResourceVersion.Tag(new string('0', 64), new string('0', 64));

    private static readonly Weights s_collation = Weights.Of(Primary);
    private static readonly Weights s_codePoints = Weights.Of(static value => value);

    internal static Expression Bind(
        ScimAttributeFilter atom,
        string literal,
        string collation,
        ParameterExpression row,
        ScimTextOrder order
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
            var first = LowerBound(literal, order);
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
        string literal,
        ScimTextOrder order
    )
    {
        // WHY: The pinned DUCET table assigns each wire character one distinct primary weight
        // and contains no contractions over this alphabet. A literal may have any number of weights.
        var alphabet = order == ScimTextOrder.CodePoint
            ? s_codePoints
            : s_collation;

        var expected = LiteralWeights(literal, order);
        var candidate = s_minimum.ToCharArray();
        for (var index = 0; index < candidate.Length; index++)
        {
            var weight = expected[index];
            if (candidate[index] == '0')
            {
                var digit = Array.BinarySearch(alphabet.Digits, weight);
                if (digit >= 0)
                {
                    candidate[index] = DigitCharacters[digit];
                    continue;
                }

                var next = ~digit;
                if (next == DigitCharacters.Length)
                {
                    return Successor(candidate, index - 1);
                }

                candidate[index] = DigitCharacters[next];

                return new string(candidate);
            }

            var fixedWeight = candidate[index] == '"'
                ? alphabet.Quote
                : alphabet.Dot;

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

        return ScimStringComparison.CompareKeys(tag, literal, order) >= 0
            ? tag
            : Successor(candidate, candidate.Length - 1);
    }

    /// <summary>Gets the leading weights of a literal, one per version tag character; zero marks its end.</summary>
    private static int[] LiteralWeights(
        string literal,
        ScimTextOrder order
    )
    {
        var weights = new int[s_minimum.Length];
        if (order == ScimTextOrder.CodePoint)
        {
            var next = 0;
            foreach (var rune in literal
                .EnumerateRunes()
                .Take(weights.Length))
            {
                // WHY: A NUL character is no end mark, but like the end it precedes every character of a tag.
                weights[next++] = rune.Value;
            }

            return weights;
        }

        var key = ScimStringComparison.GetSortKey(literal);
        for (var index = 0; index < weights.Length; index++)
        {
            weights[index] = BinaryPrimitives.ReadUInt16BigEndian(key.AsSpan(index * 2));
            if (weights[index] == 0)
            {
                break;
            }
        }

        return weights;
    }

    private static string? Successor(
        char[] candidate,
        int index
    )
    {
        for (; index >= 0; index--)
        {
            var value = DigitCharacters.IndexOf(candidate[index], StringComparison.Ordinal);
            if (value < 0)
            {
                continue;
            }

            if (value == DigitCharacters.Length - 1)
            {
                candidate[index] = '0';
                continue;
            }

            candidate[index] = DigitCharacters[value + 1];

            return new string(candidate);
        }

        return null;
    }

    private static int Primary(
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

    /// <summary>The order weights of the characters a version tag consists of.</summary>
    private sealed record Weights(
        int[] Digits,
        int Quote,
        int Dot
    )
    {
        internal static Weights Of(
            Func<char, int> weigh
        ) => new(
            DigitCharacters
                .Select(weigh)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            weigh('"'),
            weigh('.'));
    }
}
