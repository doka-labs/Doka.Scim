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
}
