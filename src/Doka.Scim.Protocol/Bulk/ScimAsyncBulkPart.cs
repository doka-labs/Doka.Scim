namespace Doka.Scim.Protocol.Bulk;

/// <summary>
///     Original-order Bulk child with resolved references, reserved identity and execution prerequisites.
/// </summary>
[PublicAPI]
public sealed record ScimAsyncBulkPart(
    int OriginalIndex,
    int ExecutionOrder,
    string? BulkId,
    string SubjectId,
    ScimBulkCommand Command,
    IReadOnlyList<int> Dependencies,
    int? FailOnErrors,
    ScimProtocolException? Failure
)
{
    /// <summary>Original indices of creates which must resolve and commit together.</summary>
    public IReadOnlyList<int> Cycle { get; init; } = [];

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAsyncBulkPart);
}
