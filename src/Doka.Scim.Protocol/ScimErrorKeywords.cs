namespace Doka.Scim.Protocol;

/// <summary>
///     The SCIM detail error keywords for <see cref="ScimProtocolException.ScimType" />, from RFC 7644 Table 9 and
///     RFC 9865 Table 3.
/// </summary>
[PublicAPI]
public static class ScimErrorKeywords
{
    /// <summary>The filter syntax was invalid, or the filter cannot be applied.</summary>
    /// <remarks>
    ///     A filter does not parse, or it compares an attribute in a way its type does not allow. The client corrects
    ///     the filter; the same request fails again.
    /// </remarks>
    public const string InvalidFilter = "invalidFilter";

    /// <summary>The filter yields more results than the service provider is willing to calculate or process.</summary>
    /// <remarks>
    ///     A search matches more resources than the host permits. The client narrows the filter; the same request
    ///     fails again while the data stays as it is.
    /// </remarks>
    public const string TooMany = "tooMany";

    /// <summary>One or more attribute values are already in use or are reserved.</summary>
    /// <remarks>
    ///     A write sets a value that another resource holds, such as <c>userName</c>. The client searches for the
    ///     resource that holds the value and then changes that resource or sends another value.
    /// </remarks>
    public const string Uniqueness = "uniqueness";

    /// <summary>The modification does not fit the target attribute's mutability or current state.</summary>
    /// <remarks>
    ///     A PUT or PATCH changes a value the schema protects, such as an assigned immutable attribute or a read-only
    ///     one. The client reads the resource and leaves the protected value out of the change.
    /// </remarks>
    public const string Mutability = "mutability";

    /// <summary>The request body structure was invalid or did not conform to the request schema.</summary>
    /// <remarks>
    ///     A body or a query does not have the structure of its message. On a channel that rejects unknown members, a
    ///     member that no schema defines has the same effect. The client corrects the request; the same request fails
    ///     again.
    /// </remarks>
    public const string InvalidSyntax = "invalidSyntax";

    /// <summary>The PATCH path was invalid or malformed.</summary>
    /// <remarks>
    ///     A path names no attribute the resource type defines, or it selects an element of a single-valued attribute.
    ///     The client compares the path with <c>/Schemas</c> and corrects it.
    /// </remarks>
    public const string InvalidPath = "invalidPath";

    /// <summary>The PATCH path did not yield an attribute or value that could be operated on.</summary>
    /// <remarks>
    ///     A PATCH selector matches no current element, or a remove has no path. The client reads the resource and
    ///     builds the change from its current values.
    /// </remarks>
    public const string NoTarget = "noTarget";

    /// <summary>A required value was missing, or a value does not fit the operation, type or schema.</summary>
    /// <remarks>
    ///     A value is missing or has the wrong type or form for its attribute. The client compares it with the
    ///     schema at <c>/Schemas</c> and corrects it; the same request fails again.
    /// </remarks>
    public const string InvalidValue = "invalidValue";

    /// <summary>The requested SCIM protocol version is not supported.</summary>
    /// <remarks>
    ///     The path names a protocol version other than <c>v2</c>, such as <c>/v1/Users</c>. The client uses the base
    ///     URL with <c>/v2</c>.
    /// </remarks>
    public const string InvalidVers = "invalidVers";

    /// <summary>The request passed sensitive information in the request URI.</summary>
    /// <remarks>
    ///     A GET search filters on a value that must not appear in a URI, such as a password. The client sends the
    ///     filter in the body of a POST request to <c>/.search</c> and treats the value of the refused request as
    ///     disclosed to logs on its way.
    /// </remarks>
    public const string Sensitive = "sensitive";

    /// <summary>The pagination cursor is invalid.</summary>
    /// <remarks>
    ///     The cursor does not belong to this search: a parameter changed, the authorization changed, or the cursor
    ///     was altered. The client starts the search again without a cursor and discards the pages it already read.
    /// </remarks>
    public const string InvalidCursor = "invalidCursor";

    /// <summary>The pagination cursor has expired.</summary>
    /// <remarks>
    ///     The next page was requested after the lifetime of the cursor. The client starts the search again without a
    ///     cursor and discards the pages it already read.
    /// </remarks>
    public const string ExpiredCursor = "expiredCursor";

    /// <summary>The count does not fit the page size limits or the count of the initial query.</summary>
    /// <remarks>
    ///     The count of a cursor search is no permitted number, or a later page names another count than the first
    ///     one. The client repeats the request with a permitted count, on a later page with the count of the first
    ///     one.
    /// </remarks>
    public const string InvalidCount = "invalidCount";
}
