namespace Doka.Scim;

/// <summary>
///     Selects how case-exact strings and references are sorted and compared with gt, ge, lt and le. Strings that
///     ignore case always follow the Unicode Collation Algorithm.
/// </summary>
[PublicAPI]
public enum ScimTextOrder
{
    /// <summary>Orders by Unicode code point, so every ASCII capital letter precedes the small letters.</summary>
    CodePoint,

    /// <summary>
    ///     Orders by the Unicode Collation Algorithm (UTS #10) with the default table, so case only separates
    ///     otherwise equal texts.
    /// </summary>
    UnicodeCollation,
}
