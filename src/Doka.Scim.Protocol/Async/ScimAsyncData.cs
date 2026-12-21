namespace Doka.Scim.Protocol.Async;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimAsyncData(
    byte[] Body,
    Dictionary<string, string[]> Headers,
    string[]? Include,
    string[]? Exclude,
    string MediaType,
    string ServiceBase,
    string DisclosureRevision,
    ScimCompatibilityProfile Profile,
    bool Sensitive,
    int MaximumJsonDepth,
    int MaximumPatchOperations,
    ScimFilterLimits PatchPathLimits,
    ScimAsyncPartData? Part = null,
    string? EntraConnectionId = null,
    ScimDuplicateUse? DuplicateUse = null,
    bool IsMeCreate = false,
    ScimLogicalWriteIdentity? LogicalWrite = null,
    bool IsSubjectAlias = false,
    string? MeSubjectKey = null,
    ScimMemberUse? MemberUse = null,
    ScimMemberCarrierWrite? MemberCarriers = null
)
{
    public required string CollectionKey { get; init; }
    public required ScimAsyncReferenceCatalog ReferenceCatalog { get; init; }

    /// <summary>
    ///     Gets the channel the request was accepted for; execution and result reads run as this channel.
    /// </summary>
    public required string? ChannelId { get; init; }

    public override string ToString() => nameof(ScimAsyncData);
}
