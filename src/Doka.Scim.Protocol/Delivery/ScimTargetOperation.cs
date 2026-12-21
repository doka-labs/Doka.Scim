namespace Doka.Scim.Protocol.Delivery;

/// <summary>Source, mapping and ordered target operation identity used by authorization and deduplication.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimTargetOperation(
    string MessageId,
    string Tenant,
    string Source,
    string Target,
    string ResourceType,
    string ResourceId,
    long? ResourceRevision,
    string Mapping,
    long Generation,
    long Sequence,
    string OperationId,
    bool Deleted,
    string? ContributionBaseSource = null,
    ScimTargetResumeMarker? Management = null,
    bool AccountProjection = false
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimTargetOperation);
}
