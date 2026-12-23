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

    /// <summary>
    ///     HTTP status of the recorded result, or null while the operation is pending or once its evidence was
    ///     removed.
    /// </summary>
    public int? Status { get; init; }
}
