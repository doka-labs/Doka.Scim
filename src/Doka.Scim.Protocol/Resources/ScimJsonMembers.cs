namespace Doka.Scim.Protocol.Resources;

/// <summary>Reads members of JSON values whose kind the caller does not know.</summary>
internal static class ScimJsonMembers
{
    /// <summary>Gets a member by its exact name, or an undefined element when the value has no such member.</summary>
    internal static JsonElement MemberOrDefault(
        this JsonElement value,
        string name
    ) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var member)
        ? member
        : default;

    /// <summary>Gets a member by its name, compared without regard to case, or null.</summary>
    internal static JsonNode? MemberIgnoringCase(
        this JsonObject? container,
        string name
    ) => container?.FirstOrDefault(member => string.Equals(member.Key, name, StringComparison.OrdinalIgnoreCase))
        .Value;
}
