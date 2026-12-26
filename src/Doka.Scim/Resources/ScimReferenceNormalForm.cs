namespace Doka.Scim;

/// <summary>
///     Brings an absolute reference into the normal form of its scheme without changing what it identifies.
/// </summary>
/// <remarks>
///     WHY: RFC 7643 sections 2.4 and 4.1.1 canonicalize URIs per RFC 3986 section 6.2. An http or https reference
///     takes the syntax-based normalization and drops the default port. A URN takes only the case rules of RFC 8141
///     section 3.1, which forbids decoding its escapes. Any other scheme defines its own equivalence, so only its
///     scheme and host change.
///     https://www.rfc-editor.org/rfc/rfc3986#section-6.2.2
///     https://www.rfc-editor.org/rfc/rfc3986#section-6.2.3
///     https://www.rfc-editor.org/rfc/rfc8141#section-3.1
/// </remarks>
internal static class ScimReferenceNormalForm
{
    private const string AuthorityMarker = "://";

    internal static string Normalize(
        string value
    )
    {
        var colon = SchemeLength(value);
        if (colon == 0)
        {
            return value;
        }

        var scheme = value[..colon]
            .ToLowerInvariant();

        var rest = value.AsSpan(colon);
        if (scheme == "urn")
        {
            return Urn(rest[1..]);
        }

        if (!rest.StartsWith(AuthorityMarker, StringComparison.Ordinal))
        {
            return string.Concat(scheme, rest);
        }

        rest = rest[AuthorityMarker.Length..];
        var end = rest.IndexOfAny("/?#");
        var authority = end < 0
            ? rest
            : rest[..end];

        var result = new StringBuilder(value.Length)
            .Append(scheme)
            .Append(AuthorityMarker);

        AppendAuthority(result, scheme, authority);
        rest = rest[authority.Length..];
        if (scheme is not ("http" or "https"))
        {
            return result
                .Append(rest)
                .ToString();
        }

        var pathEnd = rest.IndexOfAny('?', '#');
        var path = pathEnd < 0
            ? rest
            : rest[..pathEnd];

        return result
            .Append(WithoutDotSegments(Escapes(path, decode: true)))
            .Append(Escapes(rest[path.Length..], decode: true))
            .ToString();
    }

    private static string Urn(
        ReadOnlySpan<char> name
    )
    {
        var end = name.IndexOf(':');
        if (end < 0)
        {
            return string.Concat("urn:", name);
        }

        var identifier = name[..end]
            .ToString()
            .ToLowerInvariant();

        return string.Concat("urn:", identifier, Escapes(name[end..], decode: false));
    }

    private static void AppendAuthority(
        StringBuilder result,
        string scheme,
        ReadOnlySpan<char> authority
    )
    {
        var hostStart = authority.LastIndexOf('@') + 1;
        var host = authority[hostStart..];
        var portStart = host.StartsWith("[")
            ? host.IndexOf(']') + 1
            : host.IndexOf(':');

        if (portStart <= 0)
        {
            portStart = host.Length;
        }

        var name = host[..portStart]
            .ToString();

        result
            .Append(authority[..hostStart])

            // WHY: A host outside ASCII has no single lower-case form here, so it stays as given.
            .Append(
                Ascii.IsValid(name)
                    ? name.ToLowerInvariant()
                    : name);

        var port = host[portStart..];
        if (!IsDefaultPort(scheme, port))
        {
            result.Append(port);
        }
    }

    private static bool IsDefaultPort(
        string scheme,
        ReadOnlySpan<char> port
    ) => scheme switch
    {
        "http" => port is ":" or ":80",
        "https" => port is ":" or ":443",
        _ => false,
    };

    private static string Escapes(
        ReadOnlySpan<char> text,
        bool decode
    )
    {
        if (!text.Contains('%'))
        {
            return text.ToString();
        }

        var result = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] != '%'
                || index + 2 >= text.Length
                || !Uri.IsHexDigit(text[index + 1])
                || !Uri.IsHexDigit(text[index + 2]))
            {
                result.Append(text[index]);
                continue;
            }

            if (decode)
            {
                ScimReferenceUri.AppendEscape(result, text[index + 1], text[index + 2]);
            }
            else
            {
                ScimReferenceUri.AppendUpperCaseEscape(result, text[index + 1], text[index + 2]);
            }

            index += 2;
        }

        return result.ToString();
    }

    /// <summary>Removes the segments "." and ".." of an absolute path as RFC 3986 section 5.2.4 does.</summary>
    private static string WithoutDotSegments(
        string path
    )
    {
        if (!path.Contains("/.", StringComparison.Ordinal))
        {
            return path;
        }

        List<string> kept = [];
        var segments = path.Split('/');
        for (var index = 1; index < segments.Length; index++)
        {
            var segment = segments[index];
            if (segment is not ("." or ".."))
            {
                kept.Add(segment);
                continue;
            }

            if (segment == ".."
                && kept.Count > 0)
            {
                kept.RemoveAt(kept.Count - 1);
            }

            if (index == segments.Length - 1)
            {
                kept.Add(string.Empty);
            }
        }

        return "/" + string.Join('/', kept);
    }

    /// <summary>Returns the length of an RFC 3986 scheme before its colon, or zero when the value has none.</summary>
    private static int SchemeLength(
        string value
    )
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0
            || !char.IsAsciiLetter(value[0]))
        {
            return 0;
        }

        return value[..colon]
            .All(character => char.IsAsciiLetterOrDigit(character) || character is '+' or '-' or '.')
            ? colon
            : 0;
    }
}
