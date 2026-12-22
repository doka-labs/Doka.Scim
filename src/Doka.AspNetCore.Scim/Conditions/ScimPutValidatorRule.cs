namespace Doka.AspNetCore.Scim.Conditions;

/// <summary>Names the RFC that decides the validator headers of a PUT response after a transformed write.</summary>
/// <remarks>
///     RFC 7644 section 3.14 requires entity tags as an HTTP header, while RFC 9110 section 9.3.4 forbids a
///     validator in a successful PUT response unless the content was saved without transformation.
/// </remarks>
[PublicAPI]
public enum ScimPutValidatorRule
{
    /// <summary>
    ///     RFC 7644 section 3.14: the response carries <c>ETag</c>, and <c>Last-Modified</c> where known, after every
    ///     successful PUT.
    /// </summary>
    Rfc7644EntityTagHeader = 0,

    /// <summary>
    ///     RFC 9110 section 9.3.4: the response carries no validator unless the stored representation equals the
    ///     received bytes.
    /// </summary>
    Rfc9110UntransformedOnly = 1,
}
