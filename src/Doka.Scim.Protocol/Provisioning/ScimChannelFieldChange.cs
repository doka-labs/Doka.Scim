namespace Doka.Scim.Protocol.Provisioning;

/// <summary>One changed field with its prior and new value.</summary>
/// <param name="Field">The field in the form of the channel configuration.</param>
/// <param name="Before">The prior value, or an undefined element.</param>
/// <param name="After">The new value, or an undefined element.</param>
/// <param name="Differs">Whether the values differ by the characteristics of the attribute, such as caseExact.</param>
/// <param name="Writable">Whether a client can write the field.</param>
internal sealed record ScimChannelFieldChange(
    ScimChannelField Field,
    JsonElement Before,
    JsonElement After,
    bool Differs,
    bool Writable
);
