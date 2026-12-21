namespace Doka.Scim.Protocol.Mapping;

/// <summary>
///     One recipient-specific field effect. An absent nullable element represents no value, while a JSON null is an
///     explicit value.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimProfileFieldEffect(
    string Destination,
    ScimProfileFieldAction Action,
    bool Managed,
    JsonElement? Desired,
    bool HasOverride,
    JsonElement? Effective,
    long Generation,
    long Revision,
    IReadOnlyList<ScimProfileOrigin> Origins,
    IReadOnlyList<string> LinkKeys
)
{
    /// <summary>Identifies the authorized mapping for this action when released to its recipient.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MappingId { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimProfileFieldEffect);
}
