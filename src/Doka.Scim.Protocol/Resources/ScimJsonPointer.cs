namespace Doka.Scim.Protocol.Resources;

/// <summary>Escapes and unescapes the reference tokens of a JSON Pointer under RFC 6901 section 3.</summary>
internal static class ScimJsonPointer
{
    internal static string Escape(
        string token
    ) => token
        .Replace("~", "~0", StringComparison.Ordinal)
        .Replace("/", "~1", StringComparison.Ordinal);

    // WHY: RFC 6901 section 4 replaces ~1 first; the other order would turn ~01 into a slash.
    internal static string Unescape(
        string token
    ) => token
        .Replace("~1", "/", StringComparison.Ordinal)
        .Replace("~0", "~", StringComparison.Ordinal);
}
