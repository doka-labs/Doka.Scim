namespace Doka.Scim.Protocol.Async;

/// <summary>A pending circular POST and the authorized completion producer for its original transaction.</summary>
[PublicAPI]
public sealed record ScimAsyncCycleCreate(
    ScimAsyncIntent Intent,
    ScimBulkCreate Create,
    Func<ScimResourceSnapshot, CancellationToken, Task<ScimAsyncTerminal>> ProtectCompletion
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAsyncCycleCreate);
}
