namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The shape of the answer to one operation on a single resource.</summary>
internal enum ScimResourceOperationAnswer
{
    /// <summary>The write was accepted for asynchronous execution and has not completed.</summary>
    Accepted,

    /// <summary>The write was accepted for asynchronous execution and completed within the wait budget.</summary>
    Completed,

    /// <summary>A permanent redirect to the resource bound to the subject alias.</summary>
    Redirect,

    /// <summary>A read of the resource, or the confirmation that the client's copy is current.</summary>
    Read,

    /// <summary>A committed write.</summary>
    Write,
}
