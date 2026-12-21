namespace Doka.Scim.Protocol.Async;

/// <summary>Minimal index entry without request, credential or result content.</summary>
[PublicAPI]
public sealed record ScimAsyncBatchEntry(
    ScimAsyncBatchSlot Slot,
    string ResourceType,
    string Method,
    string SubjectId,
    bool? Failed
)
{
    /// <summary>Original collection identity established at acceptance.</summary>
    public required string CollectionKey { get; init; }
}
