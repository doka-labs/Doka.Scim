namespace Doka.Scim.Protocol;

/// <summary>The member names of the SCIM messages and query parameters of RFC 7644 and RFC 9865.</summary>
[PublicAPI]
public static class ScimMessageMembers
{
    /// <summary>The operations of a PATCH or Bulk request or response.</summary>
    public const string Operations = "Operations";

    /// <summary>The operation of a PATCH operation.</summary>
    public const string Op = "op";

    /// <summary>The target of a PATCH operation or the endpoint of a Bulk operation.</summary>
    public const string Path = "path";

    /// <summary>The value of a PATCH operation.</summary>
    public const string Value = "value";

    /// <summary>The HTTP method of a Bulk operation.</summary>
    public const string Method = "method";

    /// <summary>The client identifier of a Bulk operation.</summary>
    public const string BulkId = "bulkId";

    /// <summary>The resource version of a Bulk operation.</summary>
    public const string Version = "version";

    /// <summary>The request body of a Bulk operation.</summary>
    public const string Data = "data";

    /// <summary>The resource URI of a Bulk operation response.</summary>
    public const string Location = "location";

    /// <summary>The response body of a Bulk operation.</summary>
    public const string Response = "response";

    /// <summary>The HTTP status of a Bulk operation or an error.</summary>
    public const string Status = "status";

    /// <summary>The number of errors after which a Bulk request stops.</summary>
    public const string FailOnErrors = "failOnErrors";

    /// <summary>The description of an error.</summary>
    public const string Detail = "detail";

    /// <summary>The detail error keyword of an error.</summary>
    public const string ScimType = "scimType";

    /// <summary>The attributes a query returns.</summary>
    public const string Attributes = "attributes";

    /// <summary>The attributes a query leaves out.</summary>
    public const string ExcludedAttributes = "excludedAttributes";

    /// <summary>The filter of a query.</summary>
    public const string Filter = "filter";

    /// <summary>The attribute a query sorts by.</summary>
    public const string SortBy = "sortBy";

    /// <summary>The sort order of a query.</summary>
    public const string SortOrder = "sortOrder";

    /// <summary>The index of the first result.</summary>
    public const string StartIndex = "startIndex";

    /// <summary>The number of results per page.</summary>
    public const string Count = "count";

    /// <summary>The cursor of a query page.</summary>
    public const string Cursor = "cursor";

    /// <summary>The number of results of a query.</summary>
    public const string TotalResults = "totalResults";

    /// <summary>The number of results in a page.</summary>
    public const string ItemsPerPage = "itemsPerPage";

    /// <summary>The resources of a query response.</summary>
    public const string Resources = "Resources";

    /// <summary>The cursor of the next page.</summary>
    public const string NextCursor = "nextCursor";

    /// <summary>The cursor of the previous page.</summary>
    public const string PreviousCursor = "previousCursor";
}
