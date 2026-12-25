namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Moves the members of a <see cref="ScimMemberAgreement" /> to their targets before any check reads them.
/// </summary>
/// <remarks>
///     WHY: Field grants, protected selectors and the privacy rule for filters in a URL all judge defined attributes.
///     Rewriting first lets every one of them judge the target, so an agreed member cannot bypass them.
/// </remarks>
internal static partial class ScimMemberRewrite
{
    /// <summary>Rewrites a resource body for POST or PUT and returns the number of mapped members.</summary>
    internal static ReadOnlyMemory<byte> Resource(
        ScimMemberAgreement agreement,
        ReadOnlyMemory<byte> body,
        int maximumDepth,
        ScimMemberCarrierCollector? carriers,
        out int mapped
    )
    {
        mapped = 0;
        if (!Mentions(agreement, body)
            || Parse(body, maximumDepth) is not JsonObject root)
        {
            return body;
        }

        foreach (var rule in agreement.Rules)
        {
            if (Extract(rule, root, carriers) is { } value)
            {
                Place(rule, root, value);
                mapped++;
            }
        }

        return mapped == 0
            ? body
            : Serialize(root, maximumDepth);
    }

    private static JsonObject NewElement(
        ScimMemberRule rule,
        ScimMemberElement target,
        JsonNode value
    )
    {
        var element = new JsonObject { [target.Value] = value };
        foreach (var (key, fixedValue) in rule.Target.FixedValues.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            element[key] = fixedValue;
        }

        return element;
    }

    /// <summary>Removes every occurrence of the member from a body and returns its single value, or null.</summary>
    /// <remarks>
    ///     A key that names the member by its schema URN or as <c>parent.member</c>, as a PATCH value without a path
    ///     may, is an occurrence too, because event 4030 reports it under the same name.
    /// </remarks>
    private static JsonNode? Extract(
        ScimMemberRule rule,
        JsonObject root,
        ScimMemberCarrierCollector? carriers
    )
    {
        var found = TakeQualified(rule, root);
        var owner = root;
        if (!rule.SchemaIsBase)
        {
            if (Member(root, rule.Schema) is not JsonObject extension)
            {
                return found;
            }

            owner = extension;
        }

        if (rule.Parent is null)
        {
            return Take(owner, rule.Member, found);
        }

        var parentKey = KeyOrNull(owner, rule.Parent.Name);

        return parentKey is null
            ? found
            : ExtractFrom(rule, owner[parentKey], carriers, found);
    }

    private static JsonNode? TakeQualified(
        ScimMemberRule rule,
        JsonObject root
    )
    {
        JsonNode? found = null;
        foreach (var key in root
            .Select(item => item.Key)
            .Where(key => key.Contains(':', StringComparison.Ordinal) || key.Contains('.', StringComparison.Ordinal))
            .ToArray())
        {
            if (ScimFilterParser.TryParsePath(key, out var path)
                && rule.Names(path))
            {
                found = TakeKey(root, key, found);
            }
        }

        return found;
    }

    private static JsonNode? ExtractFrom(
        ScimMemberRule rule,
        JsonNode? container,
        ScimMemberCarrierCollector? carriers,
        JsonNode? found = null
    )
    {
        switch (container)
        {
            case JsonObject single:
                found = Take(single, rule.Member, found);

                break;
            case JsonArray items:
                foreach (var element in items
                    .OfType<JsonObject>()
                    .ToArray())
                {
                    if (KeyOrNull(element, rule.Member) is null)
                    {
                        continue;
                    }

                    carriers?.Found(rule, element);
                    found = Take(element, rule.Member, found);

                    // WHY: An element that carried nothing but the member, as a mirrored response shows a member
                    // without its carrier, is no element of the list; kept, it would be stored empty.
                    if (element.Count == 0)
                    {
                        items.Remove(element);
                    }
                }

                break;
        }

        return found;
    }

    private static JsonNode? Take(
        JsonObject owner,
        string member,
        JsonNode? found
    ) => KeyOrNull(owner, member) is { } key
        ? TakeKey(owner, key, found)
        : found;

    private static JsonNode? TakeKey(
        JsonObject owner,
        string key,
        JsonNode? found
    )
    {
        var value = owner[key];
        owner.Remove(key);
        if (value is null
            || value.GetValueKind() == JsonValueKind.Null)
        {
            return found;
        }

        if (found is not null
            && !JsonNode.DeepEquals(found, value))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "An agreed member carries different values.");
        }

        return found ?? value;
    }

    /// <summary>
    ///     Writes the value of a member to its target in a body, refusing a different value already there.
    /// </summary>
    private static void Place(
        ScimMemberRule rule,
        JsonObject root,
        JsonNode value
    )
    {
        var owner = root;
        if (rule.TargetPath.Schema is { } schema)
        {
            owner = Child(root, schema);
            AddSchema(root, schema);
        }

        if (rule.Element is { } element)
        {
            PlaceElement(rule, element, owner, value);

            return;
        }

        if (rule.TargetPath.SubAttribute is { } sub)
        {
            owner = Child(owner, rule.TargetPath.Attribute);
            Set(owner, sub, value);
        }
        else
        {
            Set(owner, rule.TargetPath.Attribute, value);
        }
    }

    /// <summary>
    ///     Writes the value to the receiving sub-attribute of the agreed element, adding the element if it is
    ///     missing. An element that already carries a different value is refused.
    /// </summary>
    private static void PlaceElement(
        ScimMemberRule rule,
        ScimMemberElement target,
        JsonObject owner,
        JsonNode value
    )
    {
        var key = Key(owner, target.Name);
        if (owner[key] is not JsonArray items)
        {
            if (owner[key] is not null)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The resource does not satisfy its schema.");
            }

            items = [];
            owner[key] = items;
        }

        foreach (var item in items)
        {
            if (item is JsonObject element
                && Identifies(rule, element))
            {
                Set(element, target.Value, value);

                return;
            }
        }

        items.Add(NewElement(rule, target, value.DeepClone()));
    }

    private static bool Identifies(
        ScimMemberRule rule,
        JsonObject element
    ) => rule.Target.FixedValues.All(item => KeyOrNull(element, item.Key) is { } key
        && element[key] is JsonValue candidate
        && candidate.TryGetValue<string>(out var text)
        && string.Equals(text, item.Value, StringComparison.OrdinalIgnoreCase));

    private static void Set(
        JsonObject owner,
        string name,
        JsonNode value
    )
    {
        var key = KeyOrNull(owner, name);
        if (key is not null
            && owner[key] is { } existing
            && existing.GetValueKind() != JsonValueKind.Null)
        {
            if (!JsonNode.DeepEquals(existing, value))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "An agreed member and its target carry different values.");
            }

            return;
        }

        owner[key ?? name] = value.DeepClone();
    }

    private static JsonObject Child(
        JsonObject owner,
        string name
    )
    {
        var key = KeyOrNull(owner, name);
        if (key is not null
            && owner[key] is JsonObject existing)
        {
            return existing;
        }

        if (key is not null
            && owner[key] is not null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "The resource does not satisfy its schema.");
        }

        var created = new JsonObject();
        owner[key ?? name] = created;

        return created;
    }

    private static void AddSchema(
        JsonObject root,
        string schema
    )
    {
        if (Member(root, ScimAttributeNames.Schemas) is JsonArray schemas
            && !schemas.Any(item => item is JsonValue value
                && value.TryGetValue<string>(out var text)
                && string.Equals(text, schema, StringComparison.OrdinalIgnoreCase)))
        {
            schemas.Add(schema);
        }
    }

    private static bool Mentions(
        ScimMemberAgreement agreement,
        ReadOnlyMemory<byte> body
    )
    {
        var text = Encoding.UTF8.GetString(body.Span);

        return agreement.Rules.Any(rule => text.Contains(rule.Member, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Writes a rewritten body compactly under the depth the request was read with.</summary>
    /// <remarks>WHY: The serializer's own limit of 64 would refuse a body the host's configured depth admits.</remarks>
    private static byte[] Serialize(
        JsonNode node,
        int maximumDepth
    )
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { MaxDepth = maximumDepth }))
        {
            node.WriteTo(writer);
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return buffer.WrittenSpan.ToArray();
    }

    private static JsonNode? Parse(
        ReadOnlyMemory<byte> body,
        int maximumDepth
    )
    {
        try
        {
            return JsonNode.Parse(
                body.Span,
                new JsonNodeOptions { PropertyNameCaseInsensitive = false },
                new JsonDocumentOptions { MaxDepth = maximumDepth });
        }
        catch (JsonException)
        {
            // WHY: An unreadable body is left as it is; the strict reader reports it with its own error.
            return null;
        }
        catch (ArgumentException)
        {
            // WHY: Duplicate names are left to the strict reader as well, which rejects them on its own terms.
            return null;
        }
    }

    private static JsonNode? Member(
        JsonObject owner,
        string name
    ) => KeyOrNull(owner, name) is { } key
        ? owner[key]
        : null;

    private static string Key(
        JsonObject owner,
        string name
    ) => KeyOrNull(owner, name) ?? name;

    private static string? KeyOrNull(
        JsonObject owner,
        string name
    ) => owner
        .Select(item => item.Key)
        .FirstOrDefault(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
}
