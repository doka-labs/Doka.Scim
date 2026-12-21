namespace Doka.Scim.Protocol.Async;

/// <summary>Stable directory identity and operation order preserved from an asynchronous Bulk request.</summary>
[PublicAPI]
public sealed record ScimAsyncBatchSlot(
    string Directory,
    int OriginalIndex,
    int ExecutionOrder,
    string DirectoryUri
);
