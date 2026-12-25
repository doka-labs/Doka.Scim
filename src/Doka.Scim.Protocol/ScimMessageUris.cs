namespace Doka.Scim.Protocol;

/// <summary>The message schema URIs of RFC 7644 that requests and responses name.</summary>
[PublicAPI]
public static class ScimMessageUris
{
    private const string Messages = "urn:ietf:params:scim:api:messages:2.0:";

    /// <summary>The error response.</summary>
    public const string Error = Messages + "Error";

    /// <summary>The query response.</summary>
    public const string ListResponse = Messages + "ListResponse";

    /// <summary>The PATCH request.</summary>
    public const string PatchOp = Messages + "PatchOp";

    /// <summary>A request with several operations in one body (RFC 7644 section 3.7).</summary>
    public const string BulkRequest = Messages + "BulkRequest";

    /// <summary>The results of the operations of a Bulk request (RFC 7644 section 3.7).</summary>
    public const string BulkResponse = Messages + "BulkResponse";

    /// <summary>The query request sent with POST.</summary>
    public const string SearchRequest = Messages + "SearchRequest";
}
