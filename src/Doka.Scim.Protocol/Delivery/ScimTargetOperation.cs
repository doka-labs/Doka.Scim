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
    /// <summary>
    ///     The write that caused the message: <c>create</c>, <c>replace</c>, <c>patch</c> or <c>delete</c>. Null when
    ///     no resource write caused it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Change { get; init; }

    /// <summary>
    ///     The revision before this change: of the resource, or of the account for an account projection. Null for the
    ///     first one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? PreviousRevision { get; init; }

    /// <summary>
    ///     The released fields that this change altered, in ordinal order and separated by spaces. Null when no
    ///     resource write caused the message.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChangedFields { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimTargetOperation);
}
