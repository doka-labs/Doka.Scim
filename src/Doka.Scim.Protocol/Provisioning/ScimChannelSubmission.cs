namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Lists the fields a channel sent in a write, whether or not their values changed.</summary>
/// <param name="Sent">The sent fields that hold a value after the write.</param>
/// <param name="Written">Every field the channel sent, or from which it removed a value.</param>
/// <remarks>
///     Every field a channel sends is a write of that channel, so a higher or equal rank that resends the stored value
///     takes over its origin. A PATCH sends the type values its operations address: the types of the elements an add
///     carries, the elements a selector matches with their type before and after the operation, and every type value
///     for a replacement of the whole list. A complex single-valued attribute counts per supplied sub-attribute.
/// </remarks>
internal sealed record ScimChannelSubmission(
    IReadOnlyList<ScimChannelFieldChange> Sent,
    IReadOnlySet<ScimChannelField> Written
)
{
    /// <summary>Reads the assigned fields of a replacement body.</summary>
    /// <param name="type">The resource type.</param>
    /// <param name="body">The canonical body the channel sent.</param>
    /// <param name="after">The resource after the write, whose members carry the type the store derived.</param>
    internal static ScimChannelSubmission FromBody(
        ScimResourceTypeDefinition type,
        JsonElement body,
        JsonElement after
    )
    {
        var sent = ScimChannelFieldChanges.Read(type, default, WithMemberTypes(type, body, after));

        return new ScimChannelSubmission(
            sent,
            sent
                .Select(field => field.Field)
                .ToHashSet());
    }

    /// <summary>Reads the fields of the resulting body that the PATCH operations addressed.</summary>
    internal static ScimChannelSubmission FromPatch(
        ScimResourceTypeDefinition type,
        ScimPatchResult patch,
        JsonElement after
    )
    {
        var assigned = ScimChannelFieldChanges.Read(type, default, after);
        var sentTypes = MemberTypes(type, patch.Sent, after);
        var removedTypes = MemberTypes(type, patch.Removed, after);
        var sent = assigned
            .Where(field => Covers(patch.Sent, sentTypes, field))
            .ToList();

        return new ScimChannelSubmission(
            sent,
            assigned
                .Where(field => Covers(patch.Sent, sentTypes, field) || Covers(patch.Removed, removedTypes, field))
                .Select(field => field.Field)
                .ToHashSet());
    }

    private static bool Covers(
        ScimPatchTargets targets,
        HashSet<string> memberTypes,
        ScimChannelFieldChange field
    ) => targets.Covers(field)
        || (field.TypeKey is { } key
            && memberTypes.Count > 0
            && field.Definition?.Name == ScimAttributeNames.Members
            && memberTypes.Contains(key));

    /// <summary>Gets the type keys the store derived for the members that were sent without a type.</summary>
    private static HashSet<string> MemberTypes(
        ScimResourceTypeDefinition type,
        ScimPatchTargets targets,
        JsonElement after
    ) => targets.MembersWithoutType.Count > 0
        && type.BaseSchema.TryGetAttribute(ScimAttributeNames.Members, out var members)
            ? Members(after)
                .Where(member => targets.MembersWithoutType.Contains(member.Value))
                .Select(member => ScimChannelElements.Key(members, member.Type))
                .ToHashSet(StringComparer.Ordinal)
            : [];

    private static JsonElement WithMemberTypes(
        ScimResourceTypeDefinition type,
        JsonElement body,
        JsonElement after
    )
    {
        if (type.BaseSchema.Id != ScimIdentitySchemas.Group.Id
            || JsonObject.Create(body) is not { } document
            || document[ScimAttributeNames.Members] is not JsonArray sent)
        {
            return body;
        }

        var types = Members(after)
            .DistinctBy(member => member.Value, StringComparer.Ordinal)
            .ToDictionary(member => member.Value, member => member.Type, StringComparer.Ordinal);

        foreach (var member in sent.OfType<JsonObject>())
        {
            if (member[ScimAttributeNames.Type] is null
                && member[ScimAttributeNames.Value] is JsonValue value
                && value.TryGetValue<string>(out var id)
                && types.GetValueOrDefault(id) is { } derived)
            {
                member[ScimAttributeNames.Type] = derived;
            }
        }

        return JsonSerializer.SerializeToElement(document);
    }

    private static IEnumerable<(string Value, string? Type)> Members(
        JsonElement resource
    ) => resource.MemberOrDefault(ScimAttributeNames.Members) is { ValueKind: JsonValueKind.Array } members
        ? members
            .EnumerateArray()
            .Select(member => (Value: Text(member, ScimAttributeNames.Value) ?? string.Empty,
                Type: Text(member, ScimAttributeNames.Type)))
        : [];

    private static string? Text(
        JsonElement element,
        string name
    ) => element.MemberOrDefault(name) is { ValueKind: JsonValueKind.String } value
        ? value.GetString()
        : null;
}
