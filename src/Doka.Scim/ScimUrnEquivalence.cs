namespace Doka.Scim;

/// <summary>Compares URNs by the lexical equivalence of RFC 2141 section 5, which RFC 7643 section 10.2.1 names for
/// SCIM schema URIs.</summary>
/// <remarks>The leading "urn:" token, the namespace identifier and the hex digits of %-escapes are compared without
/// case; the rest of the namespace-specific string is compared octet by octet.
/// https://www.rfc-editor.org/rfc/rfc2141#section-5</remarks>
internal static class ScimUrnEquivalence
{
    private const string Prefix = "urn:";

    internal static bool AreEquivalent(
        string? left,
        string? right
    )
    {
        if (left is null
            || right is null)
        {
            return left is null && right is null;
        }

        if (left.Length != right.Length)
        {
            return false;
        }

        var nidEnd = NamespaceEnd(left);
        if (nidEnd < 0
            || nidEnd != NamespaceEnd(right))
        {
            return string.Equals(left, right, StringComparison.Ordinal);
        }

        if (!left
            .AsSpan(0, nidEnd)
            .Equals(right.AsSpan(0, nidEnd), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var escape = 0;
        for (var i = nidEnd; i < left.Length; i++)
        {
            var a = left[i];
            var b = right[i];
            if (escape > 0)
            {
                escape--;
                if (char.ToUpperInvariant(a) != char.ToUpperInvariant(b))
                {
                    return false;
                }

                continue;
            }

            if (a != b)
            {
                return false;
            }

            if (a == '%')
            {
                escape = 2;
            }
        }

        return true;
    }

    /// <summary>Returns the position after the colon that ends the namespace identifier, or -1 for a value that does
    /// not start with the "urn:" token.</summary>
    private static int NamespaceEnd(
        string value
    )
    {
        if (!value.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        var colon = value.IndexOf(':', Prefix.Length);

        return colon < 0
            ? -1
            : colon + 1;
    }
}
