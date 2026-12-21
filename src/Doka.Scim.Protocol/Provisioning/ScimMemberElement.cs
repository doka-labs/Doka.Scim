namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The multi-valued attribute of an element target and the sub-attribute that receives the value.</summary>
/// <param name="Name">The multi-valued attribute as its schema spells it.</param>
/// <param name="Value">The receiving sub-attribute as its schema spells it.</param>
internal sealed record ScimMemberElement(
    string Name,
    string Value
);
