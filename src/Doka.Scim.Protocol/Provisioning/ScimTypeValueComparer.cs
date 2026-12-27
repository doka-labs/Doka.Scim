namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Decides which spellings of the <c>type</c> of a list element name the same type value: those that a filter
///     with <c>eq</c> takes for equal under caseExact of the sub-attribute.
/// </summary>
/// <remarks>
///     WHY: Grants, ranks, origins and the comparison of a write split a list by its type values. If they split it by
///     different rules, an unchanged element counts as removed under one spelling and added under another. The checks
///     run for each element of each response and must not allocate, so ASCII text, whose form is its lower case,
///     compares without building that form.
/// </remarks>
internal sealed class ScimTypeValueComparer : IEqualityComparer<string>
{
    private static readonly ScimTypeValueComparer s_exact = new(true);
    private static readonly ScimTypeValueComparer s_caseless = new(false);

    private readonly bool _caseExact;

    private ScimTypeValueComparer(
        bool caseExact
    )
    {
        _caseExact = caseExact;
    }

    public bool Equals(
        string? x,
        string? y
    )
    {
        if (x is null
            || y is null
            || _caseExact)
        {
            return string.Equals(x, y, StringComparison.Ordinal);
        }

        return Ascii.IsValid(x) && Ascii.IsValid(y)
            ? string.Equals(x, y, StringComparison.OrdinalIgnoreCase)
            : Key(x) == Key(y);
    }

    // WHY: A text outside ASCII can share the form of an ASCII text, so both must hash alike.
    public int GetHashCode(
        string obj
    ) => _caseExact
        ? obj.GetHashCode(StringComparison.Ordinal)
        : (Ascii.IsValid(obj)
            ? obj
            : Key(obj)).GetHashCode(StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the comparer for the type values of a multi-valued attribute.</summary>
    internal static ScimTypeValueComparer Of(
        ScimAttributeDefinition attribute
    ) => attribute.TryGetSubAttribute(ScimAttributeNames.Type, out var type) && type.CaseExact == true
        ? s_exact
        : s_caseless;

    /// <summary>Gets the form that all spellings of one type value share; the form of a form is itself.</summary>
    internal string Key(
        string typeValue
    ) => !_caseExact && Ascii.IsValid(typeValue)
        ? typeValue.ToLowerInvariant()
        : ScimStringComparison.GetKey(typeValue, _caseExact);
}
