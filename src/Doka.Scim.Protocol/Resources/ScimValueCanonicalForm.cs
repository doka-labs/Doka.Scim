namespace Doka.Scim.Protocol.Resources;

/// <summary>Canonical forms of submitted values that RFC 7643 section 2.4 asks the provider to return.</summary>
internal static class ScimValueCanonicalForm
{
    private const string ScimBulkReferenceMarker = "bulkId:";

    /// <summary>
    ///     Returns the declared spelling of a canonical "type" value that matches case-insensitively, or the submitted
    ///     value when no canonical value matches.
    /// </summary>
    /// <remarks>
    ///     WHY: RFC 7643 section 2.4 asks the provider to canonicalize multi-valued attributes by their "type"
    ///     sub-attribute, and a "type" declared caseExact false names the same value in every spelling. A value
    ///     outside the declared canonical values has no canonical spelling and stays as sent.
    ///     https://www.rfc-editor.org/rfc/rfc7643#section-2.4
    /// </remarks>
    internal static string Type(
        ScimAttributeDefinition attribute,
        string value
    )
    {
        if (attribute.Name != ScimAttributeNames.Type
            || attribute.CaseExact != false
            || attribute.CanonicalValues.IsDefaultOrEmpty)
        {
            return value;
        }

        foreach (var canonical in attribute.CanonicalValues)
        {
            if (string.Equals(canonical, value, StringComparison.OrdinalIgnoreCase))
            {
                return canonical;
            }
        }

        return value;
    }

    /// <summary>Returns a reference with its scheme and host in lowercase and every other part as submitted.</summary>
    /// <remarks>
    ///     WHY: RFC 7643 sections 2.4 and 4.1.1 canonicalize URIs per RFC 3986 section 6.2, whose case normalization
    ///     lowercases the case-insensitive scheme and host. Other parts are case-sensitive, and a relative reference
    ///     has neither component. A Bulk reference is the case-sensitive "bulkId" marker, not a scheme, and a host
    ///     outside ASCII has no single lowercase form here, so both stay as sent.
    ///     https://www.rfc-editor.org/rfc/rfc7643#section-2.4
    ///     https://www.rfc-editor.org/rfc/rfc3986#section-6.2.2.1
    /// </remarks>
    internal static string Reference(
        string value
    )
    {
        var colon = SchemeLength(value);
        if (colon <= 0
            || value.StartsWith(ScimBulkReferenceMarker, StringComparison.Ordinal))
        {
            return value;
        }

        var result = new StringBuilder(value.Length);
        result.Append(
            value
                .AsSpan(0, colon)
                .ToString()
                .ToLowerInvariant());

        var rest = value.AsSpan(colon);
        if (!rest.StartsWith("://", StringComparison.Ordinal))
        {
            return result
                .Append(rest)
                .ToString();
        }

        result.Append("://");
        rest = rest[3..];
        var authorityEnd = rest.IndexOfAny("/?#");
        var authority = authorityEnd < 0
            ? rest
            : rest[..authorityEnd];

        var hostStart = authority.LastIndexOf('@') + 1;
        var host = authority[hostStart..];
        var portStart = host.StartsWith("[")
            ? host.IndexOf(']') + 1
            : host.IndexOf(':');

        if (portStart <= 0)
        {
            portStart = host.Length;
        }

        result.Append(authority[..hostStart]);
        result.Append(
            Ascii.IsValid(host[..portStart])
                ? host[..portStart]
                    .ToString()
                    .ToLowerInvariant()
                : host[..portStart]);

        result.Append(host[portStart..]);

        return result
            .Append(rest[authority.Length..])
            .ToString();
    }

    /// <summary>Returns the length of an RFC 3986 scheme before its colon, or zero when the value has none.</summary>
    private static int SchemeLength(
        string value
    )
    {
        if (value.Length == 0
            || !char.IsAsciiLetter(value[0]))
        {
            return 0;
        }

        for (var i = 1; i < value.Length; i++)
        {
            var character = value[i];
            if (character == ':')
            {
                return i;
            }

            if (!char.IsAsciiLetterOrDigit(character)
                && character is not ('+' or '-' or '.'))
            {
                return 0;
            }
        }

        return 0;
    }
}
