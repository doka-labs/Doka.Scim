namespace Doka.Scim.Protocol.Mapping;

/// <summary>Durable provenance of one elected contribution without retaining historical field values.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimProfileOrigin(
    string Source,
    string UserId,
    long LinkRevision,
    long ResourceRevision,
    string LinkKey
)
{
    /// <summary>Identifies the mapping that produced this contribution.</summary>
    public required string ProducingMappingId { get; init; }

    /// <summary>Identifies the producing management generation, including after field ownership has ended.</summary>
    public required long ProducingGeneration { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimProfileOrigin);
}
