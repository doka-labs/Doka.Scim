namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Finds the element of a multi-valued attribute in which a client sent an agreed member: by the element the
///     client sent, without the member, or by the equality comparisons of the PATCH path that named it.
/// </summary>
/// <param name="Member">The agreed member in attribute notation, such as <c>emails.ExternalMail</c>.</param>
/// <param name="Schema">The extension URN of the multi-valued attribute, or null for the base schema.</param>
/// <param name="Attribute">The multi-valued attribute whose element carries the member.</param>
/// <param name="Template">The element as the client sent it, without the member, or null.</param>
/// <param name="Selector">The string values a PATCH path compared the element with, or null.</param>
[PublicAPI]
public sealed record ScimMemberCarrierLocator(
    string Member,
    string? Schema,
    string Attribute,
    JsonObject? Template,
    ImmutableDictionary<string, string>? Selector
);
