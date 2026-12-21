namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The shape of the answer to one Bulk request.</summary>
internal enum ScimBulkOperationAnswer
{
    /// <summary>The request used another method than POST; the channel answers it with the allowed methods.</summary>
    Method,

    /// <summary>The request was accepted for asynchronous execution and has not completed.</summary>
    Accepted,

    /// <summary>A released BulkResponse.</summary>
    Result,
}
