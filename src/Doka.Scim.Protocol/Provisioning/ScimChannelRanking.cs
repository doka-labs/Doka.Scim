namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The outcome of the rank check of one write of a channel.</summary>
/// <param name="Origins">The new origin of every field the write changes; a null origin marks a cleared field.</param>
/// <param name="Kept">The equal values of a lower rank, which the stored values of a higher rank keep.</param>
internal sealed record ScimChannelRanking(
    IReadOnlyDictionary<ScimChannelField, ScimFieldOrigin?> Origins,
    IReadOnlyList<ScimChannelFieldChange> Kept
)
{
    internal static ScimChannelRanking None { get; } = new(new Dictionary<ScimChannelField, ScimFieldOrigin?>(), []);
}
