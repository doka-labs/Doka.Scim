namespace Doka.Scim.Conformance.Tests;

/// <summary>
/// Splits C# source text into its tokens, so that two texts that differ only in formatting give the same tokens.
/// </summary>
/// <remarks>
/// Whitespace, comments, trailing commas and the indentation of raw string literals carry no meaning and are left
/// out. The text of every other literal stays as written.
/// </remarks>
internal static class SourceTokenizer
{
    internal static IReadOnlyList<string> Tokenize(
        string source
    )
    {
        var text = source.ReplaceLineEndings("\n");
        List<string> tokens = [];
        var position = 0;
        while (position < text.Length)
        {
            var end = SkipTrivia(text, position);
            if (end > position)
            {
                position = end;
                continue;
            }

            end = TokenEnd(text, position);
            var token = Normalize(text[position..end]);
            if (token is ")" or "]" or "}"
                && tokens is [.., ","])
            {
                tokens.RemoveAt(tokens.Count - 1);
            }

            tokens.Add(token);
            position = end;
        }

        return tokens;
    }

    private static int SkipTrivia(
        string text,
        int position
    )
    {
        if (char.IsWhiteSpace(text[position])
            || text[position] == '\uFEFF')
        {
            return position + 1;
        }

        if (StartsWith(text, position, "//"))
        {
            var end = text.IndexOf('\n', position);
            return end < 0
                ? text.Length
                : end;
        }

        return StartsWith(text, position, "/*")
            ? text.IndexOf("*/", position + 2, StringComparison.Ordinal) + 2
            : position;
    }

    private static int TokenEnd(
        string text,
        int position
    )
    {
        var literal = LiteralEnd(text, position);
        if (literal > position)
        {
            return literal;
        }

        var end = position + 1;
        if (!IsWord(text[position])
            && text[position] != '@')
        {
            return end;
        }

        while (end < text.Length
            && IsWord(text[end]))
        {
            end++;
        }

        return end;
    }

    /// <summary>Returns the end of the string or character literal at a position, or the position without one.</summary>
    private static int LiteralEnd(
        string text,
        int position
    )
    {
        if (text[position] == '\'')
        {
            return QuotedEnd(text, position + 1, '\'', false, false);
        }

        var quote = position;
        while (quote < text.Length
            && text[quote] is '$' or '@')
        {
            quote++;
        }

        if (quote == text.Length
            || text[quote] != '"')
        {
            return position;
        }

        var content = quote;
        while (content < text.Length
            && text[content] == '"')
        {
            content++;
        }

        var quotes = content - quote;
        if (quotes >= 3)
        {
            return text.IndexOf(new string('"', quotes), content, StringComparison.Ordinal) + quotes;
        }

        var prefix = text[position..quote];

        return QuotedEnd(text, quote + 1, '"', prefix.Contains('@'), prefix.Contains('$'));
    }

    private static int QuotedEnd(
        string text,
        int position,
        char quote,
        bool verbatim,
        bool interpolated
    )
    {
        while (text[position] != quote
            || (verbatim && StartsWith(text, position, "\"\"")))
        {
            position = text[position] switch
            {
                '\\' when !verbatim => position + 2,
                '"' when verbatim => position + 2,
                '{' when interpolated && text[position + 1] == '{' => position + 2,
                '{' when interpolated => HoleEnd(text, position + 1),
                _ => position + 1,
            };
        }

        return position + 1;
    }

    // WHY: The expression of an interpolation may hold literals of its own, whose quotes do not end the outer one.
    private static int HoleEnd(
        string text,
        int position
    )
    {
        for (var depth = 1; depth > 0;)
        {
            var literal = LiteralEnd(text, position);
            if (literal > position)
            {
                position = literal;
                continue;
            }

            depth += text[position] switch
            {
                '{' => 1,
                '}' => -1,
                _ => 0,
            };

            position++;
        }

        return position;
    }

    // WHY: The formatter indents a raw string literal with the code around it. The whitespace before its closing
    // quotes is not part of the value.
    private static string Normalize(
        string token
    )
    {
        var last = token.LastIndexOf('\n');
        if (last < 0
            || !token.EndsWith("\"\"\"", StringComparison.Ordinal))
        {
            return token;
        }

        var closing = token[(last + 1)..];
        var indentation = closing[..^closing.TrimStart()
            .Length];

        return token.Replace("\n" + indentation, "\n", StringComparison.Ordinal);
    }

    private static bool IsWord(
        char character
    ) => character == '_' || char.IsLetterOrDigit(character);

    private static bool StartsWith(
        string text,
        int position,
        string value
    ) => string.CompareOrdinal(text, position, value, 0, value.Length) == 0;
}
