namespace Doka.Scim.Protocol;

/// <summary>
///     The HTTP header names that SCIM requests and responses use, as constants so that switches and patterns can use
///     them.
/// </summary>
[PublicAPI]
public static class ScimHttpHeaders
{
    /// <summary>The Accept request header of RFC 9110.</summary>
    public const string Accept = "Accept";

    /// <summary>The Accept-Encoding request header of RFC 9110.</summary>
    public const string AcceptEncoding = "Accept-Encoding";

    /// <summary>The Accept-Patch response header of RFC 5789.</summary>
    public const string AcceptPatch = "Accept-Patch";

    /// <summary>The Authorization request header of RFC 9110.</summary>
    public const string Authorization = "Authorization";

    /// <summary>The Cache-Control header of RFC 9111.</summary>
    public const string CacheControl = "Cache-Control";

    /// <summary>The Content-Encoding header of RFC 9110.</summary>
    public const string ContentEncoding = "Content-Encoding";

    /// <summary>The Cookie request header of RFC 6265.</summary>
    public const string Cookie = "Cookie";

    /// <summary>The ETag response header of RFC 9110.</summary>
    public const string ETag = "ETag";

    /// <summary>The If-Match request header of RFC 9110.</summary>
    public const string IfMatch = "If-Match";

    /// <summary>The If-Modified-Since request header of RFC 9110.</summary>
    public const string IfModifiedSince = "If-Modified-Since";

    /// <summary>The If-None-Match request header of RFC 9110.</summary>
    public const string IfNoneMatch = "If-None-Match";

    /// <summary>The If-Unmodified-Since request header of RFC 9110.</summary>
    public const string IfUnmodifiedSince = "If-Unmodified-Since";

    /// <summary>The Last-Modified response header of RFC 9110.</summary>
    public const string LastModified = "Last-Modified";

    /// <summary>The Location response header of RFC 9110.</summary>
    public const string Location = "Location";

    /// <summary>The Prefer request header of RFC 7240.</summary>
    public const string Prefer = "Prefer";

    /// <summary>The Preference-Applied response header of RFC 7240.</summary>
    public const string PreferenceApplied = "Preference-Applied";

    /// <summary>The Retry-After response header of RFC 9110.</summary>
    public const string RetryAfter = "Retry-After";

    /// <summary>The Set-Txn response header of RFC 9967.</summary>
    public const string SetTxn = "Set-Txn";

    /// <summary>The Vary response header of RFC 9110.</summary>
    public const string Vary = "Vary";
}
