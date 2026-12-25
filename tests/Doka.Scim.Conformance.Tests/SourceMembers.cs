namespace Doka.Scim.Conformance.Tests;

/// <summary>One member declaration with its attributes and body, as the tokens of its source text.</summary>
/// <param name="Type">The name of the type that declares the member.</param>
/// <param name="Head">The tokens before the body that lie outside every bracket; the member name is one of them.</param>
/// <param name="Tokens">Every token of the declaration.</param>
internal sealed record SourceMember(
    string Type,
    IReadOnlySet<string> Head,
    IReadOnlyList<string> Tokens
);

/// <summary>Finds the member declarations of the types in one C# source file.</summary>
/// <remarks>
/// WHY: A compiler library would be a new dependency for one purpose. The test sources use file-scoped namespaces and
/// declare one member per statement, so matching brackets is enough to separate the members.
/// </remarks>
internal static class SourceMembers
{
    private static readonly string[] s_typeKeywords = ["class", "struct", "record", "interface", "enum"];

    internal static IReadOnlyList<SourceMember> Read(
        string source
    )
    {
        var tokens = SourceTokenizer.Tokenize(source);
        List<SourceMember> members = [];
        ReadBody(tokens, 0, string.Empty, members);

        return members;
    }

    /// <summary>Reads members up to the bracket that closes the body and returns the position behind it.</summary>
    private static int ReadBody(
        IReadOnlyList<string> tokens,
        int position,
        string type,
        List<SourceMember> members
    )
    {
        while (position < tokens.Count
            && tokens[position] != "}")
        {
            position = ReadMember(tokens, position, type, members);
        }

        return position + 1;
    }

    private static int ReadMember(
        IReadOnlyList<string> tokens,
        int start,
        string type,
        List<SourceMember> members
    )
    {
        var head = new HashSet<string>(StringComparer.Ordinal);
        string? nested = null;
        var hasParameters = false;
        var hasValue = false;
        var hasBody = false;
        var depth = 0;
        for (var position = start; position < tokens.Count; position++)
        {
            var token = tokens[position];
            if (depth == 0)
            {
                // WHY: The values of an enumeration end without a separator at the bracket of their type.
                if (token == "}")
                {
                    return position;
                }

                if (token == "{"
                    && nested is not null)
                {
                    return ReadBody(tokens, position + 1, nested, members);
                }

                if (nested is null
                    && !hasParameters
                    && !hasValue
                    && s_typeKeywords.Contains(token))
                {
                    nested = tokens[position + 1];
                }

                hasParameters |= token == "(";
                hasValue |= token == "=";
                hasBody |= token == "{";
                if (!hasValue
                    && !hasBody)
                {
                    head.Add(token);
                }
            }

            depth += token switch
            {
                "(" or "[" or "{" => 1,
                ")" or "]" or "}" => -1,
                _ => 0,
            };

            if (depth == 0
                && Ends(tokens, position, hasValue))
            {
                members.Add(new SourceMember(type, head, Slice(tokens, start, position + 1)));
                return position + 1;
            }
        }

        return tokens.Count;
    }

    // WHY: The closing brace ends a method or property, but not an object initializer or an accessor list that an
    // initial value follows.
    private static bool Ends(
        IReadOnlyList<string> tokens,
        int position,
        bool hasValue
    ) => tokens[position] == ";"
        || (tokens[position] == "}" && !hasValue && (position + 1 == tokens.Count || tokens[position + 1] != "="));

    private static string[] Slice(
        IReadOnlyList<string> tokens,
        int start,
        int end
    ) => tokens
        .Skip(start)
        .Take(end - start)
        .ToArray();
}
