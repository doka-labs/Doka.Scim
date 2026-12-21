namespace Doka.Scim.Protocol.Async;

/// <summary>Persistent state of one original operation; protected result bytes are absent until completion.</summary>
[PublicAPI]
public sealed record ScimAsyncRecord(
    ScimAsyncIntent Intent,
    DateTimeOffset Accepted,
    DateTimeOffset? Completed,
    byte[]? ProtectedResult,
    bool Removed
)
{
    /// <summary>
    ///     When a worker last picked the operation for execution; null while it only waits. For a completed operation
    ///     it is the start of the execution that produced the result, until expired evidence is cleared.
    /// </summary>
    public DateTimeOffset? Started { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAsyncRecord);
}
