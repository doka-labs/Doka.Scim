namespace Doka.Scim.Protocol.Provisioning;

/// <summary>One changed field with its prior and new value.</summary>
/// <param name="Field">The field in the form of the channel configuration.</param>
/// <param name="Definition">The attribute that declares the values, or null when no schema declares it.</param>
/// <param name="TypeKey">
///     The key of the type value whose list elements the field stands for, as
/// <see cref="ScimChannelElements.GroupByType" /> forms it, or null when the field stands for no such elements.
/// </param>
/// <param name="Before">The prior value, or an undefined element.</param>
/// <param name="After">The new value, or an undefined element.</param>
/// <param name="Writable">Whether a client can write the field.</param>
internal sealed record ScimChannelFieldChange(
    ScimChannelField Field,
    ScimAttributeDefinition? Definition,
    string? TypeKey,
    JsonElement Before,
    JsonElement After,
    bool Writable
);
