namespace Doka.Scim;

/// <summary>Parses SCIM reference values independently of URL fetching and target authorization.</summary>
[PublicAPI]
public static class ScimReferenceUri
{
    internal static bool IsUnreserved(
        char value
    ) => char.IsAsciiLetterOrDigit(value) || value is '-' or '.' or '_' or '~';

    internal static string NormalizePathEscapes(
        string path
    )
    {
        var first = path.IndexOf('%', StringComparison.Ordinal);
        var unicode = path
            .AsSpan()
            .IndexOfAnyExceptInRange((char)0, (char)127);

        if (unicode >= 0
            && (first < 0 || unicode < first))
        {
            first = unicode;
        }

        if (first < 0)
        {
            return path;
        }

        var result = new StringBuilder(path.Length).Append(path, 0, first);
        for (var index = first; index < path.Length; index++)
        {
            if (!char.IsAscii(path[index]))
            {
                var end = index + 1;
                while (end < path.Length
                    && !char.IsAscii(path[end]))
                {
                    end++;
                }

                result.Append(Uri.EscapeDataString(path.AsSpan(index, end - index)));
                index = end - 1;
                continue;
            }

            if (path[index] != '%'
                || index + 2 >= path.Length
                || !Uri.IsHexDigit(path[index + 1])
                || !Uri.IsHexDigit(path[index + 2]))
            {
                result.Append(path[index]);
                continue;
            }

            AppendEscape(result, path[index + 1], path[index + 2]);
            index += 2;
        }

        return result.ToString();
    }

    /// <summary>Appends the character of an escape when it is unreserved, otherwise the escape in upper case.</summary>
    internal static void AppendEscape(
        StringBuilder result,
        char high,
        char low
    )
    {
        var value = (char)((Uri.FromHex(high) << 4) + Uri.FromHex(low));
        if (IsUnreserved(value))
        {
            result.Append(value);
        }
        else
        {
            AppendUpperCaseEscape(result, high, low);
        }
    }

    internal static void AppendUpperCaseEscape(
        StringBuilder result,
        char high,
        char low
    ) => result
        .Append('%')
        .Append(char.ToUpperInvariant(high))
        .Append(char.ToUpperInvariant(low));

    /// <summary>Gets whether the text is an absolute URI of RFC 3986.</summary>
    /// <remarks>
    ///     WHY: .NET also accepts an IRI, while a URI holds only ASCII characters.
    ///     https://www.rfc-editor.org/rfc/rfc3986#section-2
    /// </remarks>
    internal static bool IsAbsoluteUri(
        string text
    ) => Ascii.IsValid(text) && Uri.IsWellFormedUriString(text, UriKind.Absolute);

    /// <summary>Parses an RFC 3986 absolute or relative reference without resolving it.</summary>
    /// <remarks>Text with characters outside ASCII is not a URI and has to arrive percent-encoded.</remarks>
    public static bool TryParse(
        string? text,
        [NotNullWhen(true)] out Uri? reference
    )
    {
        reference = null;
        if (string.IsNullOrEmpty(text)
            || text.Contains('\\')
            || !Ascii.IsValid(text))
        {
            return false;
        }

        var end = text
            .AsSpan()
            .IndexOfAny('/', '?', '#');

        var first = end < 0
            ? text.AsSpan()
            : text.AsSpan(0, end);

        if (first.Contains(':'))
        {
            return Uri.TryCreate(text, UriKind.Absolute, out reference)
                && (reference.IsWellFormedOriginalString() || HasEscapedHierarchicalPath(text));
        }

        // WHY: System.Uri rejects legal query and fragment separators in relative IsWellFormedOriginalString checks.
        var syntax = text.StartsWith("//", StringComparison.Ordinal)
            ? "https:" + text
            : "https://validation.invalid/" + text;

        return (Uri.IsWellFormedUriString(syntax, UriKind.Absolute) || HasEscapedHierarchicalPath(syntax))
            && Uri.TryCreate(text, UriKind.Relative, out reference);
    }

    private static bool HasEscapedHierarchicalPath(
        string text
    )
    {
        var scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 1)
        {
            return false;
        }

        var authority = scheme + 3;
        var offset = text
            .AsSpan(authority)
            .IndexOfAny('/', '?', '#');

        if (offset < 0
            || text[authority + offset] != '/')
        {
            return false;
        }

        var start = authority + offset;
        var end = text
            .AsSpan(start)
            .IndexOfAny('?', '#');

        var path = end < 0
            ? text.AsSpan(start)
            : text.AsSpan(start, end);

        if (!path.Contains('%')
            || !IsAbsolutePath(path, allowUnicode: false))
        {
            return false;
        }

        return Uri.IsWellFormedUriString(
            string.Concat(text.AsSpan(0, start), "/", text.AsSpan(start + path.Length)),
            UriKind.Absolute);
    }

    // WHY: System.Uri's IRI check rejects valid escaped UTF-8 mixed with escaped spaces.
    internal static bool IsAbsolutePath(
        ReadOnlySpan<char> path,
        bool allowUnicode
    )
    {
        if (path.IsEmpty
            || path[0] != '/')
        {
            return false;
        }

        for (var index = 1; index < path.Length; index++)
        {
            var c = path[index];
            if (char.IsAsciiLetterOrDigit(c)
                || "-._~!$&'()*+,;=:@/".Contains(c)
                || (allowUnicode && !char.IsAscii(c)))
            {
                continue;
            }

            if (c != '%'
                || index + 2 >= path.Length
                || !Uri.IsHexDigit(path[index + 1])
                || !Uri.IsHexDigit(path[index + 2]))
            {
                return false;
            }

            index += 2;
        }

        return true;
    }

    /// <summary>
    ///     Tests whether a parsed reference can denote an HTTP or HTTPS target when resolved at a trusted HTTP service
    ///     root.
    /// </summary>
    public static bool IsHttpTarget(
        Uri reference
    )
    {
        ArgumentNullException.ThrowIfNull(reference);

        return !reference.IsAbsoluteUri || reference.Scheme is "http" or "https";
    }

    /// <summary>
    ///     Checks syntax and scheme against the field declarations before inventory-specific target binding.
    /// </summary>
    public static bool Accepts(
        ScimAttributeDefinition field,
        string text
    )
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(text);

        return field is { Type: ScimAttributeType.Reference, ReferenceTypes.IsEmpty: false }
            && TryParse(text, out var reference)
            && (field.ReferenceTypes.Contains(ScimReferenceTypes.Uri) || IsHttpTarget(reference));
    }
}
