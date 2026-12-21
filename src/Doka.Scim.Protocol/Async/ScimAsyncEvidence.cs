namespace Doka.Scim.Protocol.Async;

/// <summary>Authorized diagnostic evidence without request bodies, tokens, secrets or response documents.</summary>
[PublicAPI]
public sealed record ScimAsyncEvidence(
    string TransactionId,
    string ResourceType,
    string SubjectId,
    string Method,
    DateTimeOffset Accepted,
    DateTimeOffset Started,
    DateTimeOffset Completed,
    int Status,
    long? ResourceRevision,
    string? ReasonCode,
    ScimAsyncBatchSlot? BatchSlot
)
{
    /// <summary>Original collection identity established at acceptance.</summary>
    public required string CollectionKey { get; init; }
}
