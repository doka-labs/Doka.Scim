namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimPublicationState
{
    private sealed partial class Publication
    {
        private static readonly string[] s_suppliedNames = [ScimAttributeNames.Type, ScimAttributeNames.Ref];

        private JsonObject? _visible;

        private Dictionary<string, JsonObject> VisibleMembers => field ??= Members(_visible);

        /// <summary>
        ///     Adds the type and reference that the provider supplied to the group members an operation assigns, as far
        ///     as the recipient may see them.
        /// </summary>
        /// <remarks>
        ///     WHY: A client may send a member with its <c>value</c> alone, and the store then supplies the rest. RFC
        ///     9967 section 2.4 lets a Full event reflect the final representation, and its Figure 6 shows a PATCH
        ///     that adds a member with its <c>$ref</c>. Without these values the replay differs from the stored group.
        ///     https://www.rfc-editor.org/rfc/rfc9967.html#section-2.4
        /// </remarks>
        private JsonElement WithSuppliedMemberValues(
            ScimPatchPath target,
            JsonElement value
        )
        {
            if (target.Child is not null
                || target.Parent.Name != ScimAttributeNames.Members
                || target.SchemaId != ScimIdentitySchemas.Group.Id)
            {
                return value;
            }

            var node = JsonNode.Parse(value.GetRawText(), new JsonNodeOptions { PropertyNameCaseInsensitive = true });
            var supplied = false;
            foreach (var member in node is JsonArray list
                ? list.OfType<JsonObject>()
                : new[] { node }.OfType<JsonObject>())
            {
                if (Identifier(member) is { } id
                    && VisibleMembers.TryGetValue(id, out var stored))
                {
                    supplied |= Supply(member, stored);
                }
            }

            return supplied
                ? JsonSerializer.SerializeToElement(node)
                : value;
        }

        private static bool Supply(
            JsonObject member,
            JsonObject stored
        )
        {
            var supplied = false;
            foreach (var name in s_suppliedNames)
            {
                if (member[name] is not null)
                {
                    continue;
                }

                // WHY: RFC 7643 section 2.5 makes a null equal to an absent value. Entra sends "$ref": null, which
                // must not count as a reference for a recipient that may not see one.
                supplied |= member.Remove(name);
                if (stored[name] is { } value)
                {
                    member[name] = value.DeepClone();
                    supplied = true;
                }
            }

            return supplied;
        }

        private static Dictionary<string, JsonObject> Members(
            JsonObject? resource
        )
        {
            var members = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            foreach (var member in (resource?[ScimAttributeNames.Members] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Identifier(member) is { } id)
                {
                    members.TryAdd(id, member);
                }
            }

            return members;
        }

        private static string? Identifier(
            JsonObject member
        ) => member[ScimAttributeNames.Value] is JsonValue value && value.TryGetValue<string>(out var id)
            ? id
            : null;
    }
}
