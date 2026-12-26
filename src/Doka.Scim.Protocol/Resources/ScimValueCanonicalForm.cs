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

    /// <summary>Returns a reference in the normal form of its scheme, or as submitted when it has none.</summary>
    /// <remarks>
    ///     WHY: A Bulk reference starts with the case-sensitive "bulkId" marker of RFC 7644 section 3.7.2, which is
    ///     not a scheme, so it stays as sent. A relative reference has no scheme and stays as sent too.
    ///     https://www.rfc-editor.org/rfc/rfc7643#section-2.4
    ///     https://www.rfc-editor.org/rfc/rfc7644#section-3.7.2
    /// </remarks>
    internal static string Reference(
        string value
    ) => value.StartsWith(ScimBulkReferenceMarker, StringComparison.Ordinal)
        ? value
        : ScimReferenceNormalForm.Normalize(value);
}
