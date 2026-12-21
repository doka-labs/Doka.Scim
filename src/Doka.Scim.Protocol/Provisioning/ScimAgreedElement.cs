namespace Doka.Scim.Protocol.Provisioning;

/// <summary>An element of a multi-valued attribute that a member agreement fills and its mirrored view hides.</summary>
/// <param name="Schema">The extension URN of the multi-valued attribute, or null for the base schema.</param>
/// <param name="Attribute">The multi-valued attribute.</param>
/// <param name="FixedValues">The sub-attribute values that identify the element.</param>
/// <param name="Receiver">The sub-attribute that receives the value of the member.</param>
[PublicAPI]
public sealed record ScimAgreedElement(
    string? Schema,
    string Attribute,
    ImmutableDictionary<string, string> FixedValues,
    string Receiver
);
