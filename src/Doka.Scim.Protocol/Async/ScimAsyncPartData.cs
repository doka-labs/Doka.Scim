namespace Doka.Scim.Protocol.Async;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimAsyncPartData(
    string? BulkId,
    string? Version,
    int[] Dependencies,
    int? FailOnErrors,
    int? FailedStatus,
    string? FailedType,
    string? FailedDetail,
    int[]? Cycle = null
)
{
    public override string ToString() => nameof(ScimAsyncPartData);
}
