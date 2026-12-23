namespace Doka.Scim.Protocol;

/// <summary>
///     The HTTP method tokens of RFC 9110 section 9 that SCIM requests and Bulk operations use. Method tokens are case
///     sensitive, so compare them ordinally.
/// </summary>
[PublicAPI]
public static class ScimHttpMethods
{
    /// <summary>The GET method.</summary>
    public const string Get = "GET";

    /// <summary>The HEAD method.</summary>
    public const string Head = "HEAD";

    /// <summary>The POST method.</summary>
    public const string Post = "POST";

    /// <summary>The PUT method.</summary>
    public const string Put = "PUT";

    /// <summary>The PATCH method of RFC 5789.</summary>
    public const string Patch = "PATCH";

    /// <summary>The DELETE method.</summary>
    public const string Delete = "DELETE";

    /// <summary>The OPTIONS method.</summary>
    public const string Options = "OPTIONS";

    /// <summary>The CONNECT method.</summary>
    public const string Connect = "CONNECT";

    /// <summary>The TRACE method.</summary>
    public const string Trace = "TRACE";

    /// <summary>Gets whether the provider recognizes the method token.</summary>
    /// <remarks>
    ///     WHY: A recognized method that the target does not allow answers 405, and an unrecognized one answers 501.
    ///     The token is case-sensitive, so <c>get</c> is an unrecognized method.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-9.1
    /// </remarks>
    internal static bool IsRecognized(
        string method
    ) => method is Get or Head or Post or Put or Patch or Delete or Options or Connect or Trace;
}
