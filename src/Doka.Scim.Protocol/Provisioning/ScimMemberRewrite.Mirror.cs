namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimMemberRewrite
{
    /// <summary>
    ///     Turns a selected representation into the view of the client whose agreement mirrors its members: each
    ///     target the client may read becomes its member again, where the client sent it.
    /// </summary>
    /// <remarks>
    ///     WHY: A client that reads its resource back and compares it, or sends the read representation with PUT,
    ///     expects its own member. The view hides the targets, so such a client never sees a value twice; it runs
    ///     after the read projection, so only a target the client may read yields a member.
    /// </remarks>
    /// <param name="agreement">The agreement of the reading client.</param>
    /// <param name="selected">The representation after the read projection; changed in place.</param>
    /// <param name="isCarrier">Whether an element of a parent list is where the client sent a member.</param>
    internal static void Mirror(
        ScimMemberAgreement agreement,
        JsonObject selected,
        Func<ScimMemberRule, JsonObject, bool> isCarrier
    )
    {
        List<(ScimMemberRule Rule, JsonNode Value)> values = [];
        foreach (var rule in agreement.Rules)
        {
            if (TargetValue(rule, selected) is { } value)
            {
                values.Add((rule, value));
            }
        }

        HashSet<string> touched = new(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in agreement.Rules)
        {
            RemoveTarget(rule, selected, touched);
        }

        foreach (var (rule, value) in values)
        {
            PlaceMember(rule, selected, value, isCarrier, touched);
        }

        foreach (var schema in touched)
        {
            if (KeyOrNull(selected, schema) is { } key
                && selected[key] is JsonObject { Count: 0 })
            {
                selected.Remove(key);
                RemoveSchema(selected, schema);
            }
        }
    }

    private static JsonObject? TargetOwner(
        ScimMemberRule rule,
        JsonObject selected
    ) => rule.TargetPath.Schema is { } schema
        ? Member(selected, schema) as JsonObject
        : selected;

    private static JsonNode? TargetValue(
        ScimMemberRule rule,
        JsonObject selected
    )
    {
        if (TargetOwner(rule, selected) is not { } owner)
        {
            return null;
        }

        if (rule.Element is { } element)
        {
            return (Member(owner, element.Name) as JsonArray)
                ?.OfType<JsonObject>()
                .Where(item => Identifies(rule, item))
                .Select(item => Member(item, element.Value))
                .FirstOrDefault(value => value is not null && value.GetValueKind() != JsonValueKind.Null)
                ?.DeepClone();
        }

        var container = rule.TargetPath.SubAttribute is null
            ? owner
            : Member(owner, rule.TargetPath.Attribute) as JsonObject;

        var name = rule.TargetPath.SubAttribute ?? rule.TargetPath.Attribute;

        return container is not null
            && Member(container, name) is { } found
            && found.GetValueKind() != JsonValueKind.Null
                ? found.DeepClone()
                : null;
    }

    private static void RemoveTarget(
        ScimMemberRule rule,
        JsonObject selected,
        HashSet<string> touched
    )
    {
        if (TargetOwner(rule, selected) is not { } owner)
        {
            return;
        }

        if (rule.TargetPath.Schema is { } schema)
        {
            touched.Add(schema);
        }

        if (rule.Element is { } element)
        {
            if (KeyOrNull(owner, element.Name) is { } listKey
                && owner[listKey] is JsonArray list)
            {
                foreach (var item in list
                    .OfType<JsonObject>()
                    .Where(item => Identifies(rule, item))
                    .ToArray())
                {
                    list.Remove(item);
                }

                if (list.Count == 0)
                {
                    owner.Remove(listKey);
                }
            }

            return;
        }

        if (rule.TargetPath.SubAttribute is not { } sub)
        {
            Drop(owner, rule.TargetPath.Attribute);

            return;
        }

        if (KeyOrNull(owner, rule.TargetPath.Attribute) is { } parentKey
            && owner[parentKey] is JsonObject parent)
        {
            Drop(parent, sub);
            if (parent.Count == 0)
            {
                owner.Remove(parentKey);
            }
        }
    }

    private static void PlaceMember(
        ScimMemberRule rule,
        JsonObject selected,
        JsonNode value,
        Func<ScimMemberRule, JsonObject, bool> isCarrier,
        HashSet<string> touched
    )
    {
        var owner = selected;
        if (!rule.SchemaIsBase)
        {
            owner = Child(selected, rule.Schema);
            AddSchema(selected, rule.Schema);
            touched.Remove(rule.Schema);
        }

        if (rule.Parent is not { } parent)
        {
            owner[Key(owner, rule.Member)] = value;

            return;
        }

        if (!parent.MultiValued)
        {
            Child(owner, parent.Name)[rule.Member] = value;

            return;
        }

        var listKey = Key(owner, parent.Name);
        if (owner[listKey] is not JsonArray list)
        {
            list = [];
            owner[listKey] = list;
        }

        // WHY: Without its recorded carrier the member still reaches the client, in an element of its own, so the
        // client does not see the value as missing and send it again.
        if (list
                .OfType<JsonObject>()
                .FirstOrDefault(item => isCarrier(rule, item)) is { } carrier)
        {
            carrier[rule.Member] = value;
        }
        else
        {
            list.Add(new JsonObject { [rule.Member] = value });
        }
    }

    private static void Drop(
        JsonObject owner,
        string name
    )
    {
        if (KeyOrNull(owner, name) is { } key)
        {
            owner.Remove(key);
        }
    }

    private static void RemoveSchema(
        JsonObject root,
        string schema
    )
    {
        if (Member(root, ScimAttributeNames.Schemas) is JsonArray schemas
            && schemas.FirstOrDefault(item => item is JsonValue value
                && value.TryGetValue<string>(out var text)
                && string.Equals(text, schema, StringComparison.OrdinalIgnoreCase)) is { } entry)
        {
            schemas.Remove(entry);
        }
    }
}
