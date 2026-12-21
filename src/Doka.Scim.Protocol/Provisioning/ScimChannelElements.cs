namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Applies the grants per type value of a channel to the elements of multi-valued attributes with a
/// <c>type</c> sub-attribute.
/// </summary>
/// <remarks>
///     WHY: A channel granted <c>emails[type eq "work"]</c> sees no element of another type. Such an element does not
///     exist for the channel: a read omits it, a write keeps it, and a write cannot add one.
/// </remarks>
internal static class ScimChannelElements
{
    /// <summary>Gets the typed multi-valued attributes of a resource type with the schema that declares them.</summary>
    private static IEnumerable<(string SchemaId, ScimAttributeDefinition Attribute)> Typed(
        ScimResourceTypeDefinition type
    ) => type
        .BaseSchema
        .Attributes
        .Select(attribute => (type.BaseSchema.Id, attribute))
        .Concat(
            type.Extensions.SelectMany(extension
                => extension.Schema.Attributes.Select(attribute => (extension.Schema.Id, attribute))))
        .Where(pair => IsTyped(pair.attribute));

    internal static bool IsTyped(
        ScimAttributeDefinition attribute
    ) => attribute is { Type: ScimAttributeType.Complex, MultiValued: true }
        && attribute.TryGetSubAttribute(ScimAttributeNames.Type, out _);

    /// <summary>
    ///     Gets the type values a channel may read, or write when <paramref name="write" /> is set, or null when the
    ///     scope names no channel or the channel may access every element.
    /// </summary>
    internal static IReadOnlySet<string>? Types(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string schemaId,
        string attribute,
        bool write
    ) => scope is { ChannelId: { } channel, ChannelFields: { } fields }
        ? fields.ElementTypes(channel, type, schemaId, attribute, write)
        : null;

    /// <summary>Gets whether an element belongs to the granted type values.</summary>
    private static bool Covers(
        IReadOnlySet<string>? types,
        JsonNode? element
    ) => types is null || (TypeOf(element) is { } value && types.Contains(value));

    /// <summary>Removes the elements the channel of the scope may not read, in place.</summary>
    internal static void Hide(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonObject document
    )
    {
        if (scope.ChannelFields is null)
        {
            return;
        }

        foreach (var (schemaId, attribute) in Typed(type))
        {
            if (List(type, document, schemaId, attribute.Name) is { } list
                && Types(scope, type, schemaId, attribute.Name, false) is { } readable)
            {
                Remove(list, element => !Covers(readable, element));
            }
        }
    }

    /// <summary>Returns the resource without the elements the channel may neither read nor write.</summary>
    internal static JsonElement WithoutHidden(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonElement resource
    )
    {
        if (scope.ChannelFields is null
            || JsonObject.Create(resource) is not { } document)
        {
            return resource;
        }

        var removed = false;
        foreach (var (schemaId, attribute) in Typed(type))
        {
            if (List(type, document, schemaId, attribute.Name) is { } list
                && Hidden(scope, type, schemaId, attribute.Name) is { } hidden)
            {
                removed |= Remove(list, hidden);
            }
        }

        return removed
            ? JsonSerializer.SerializeToElement(document)
            : resource;
    }

    /// <summary>
    ///     Puts the stored elements the channel may neither read nor write back into the desired body at their stored
    ///     positions, and sets <c>primary</c> to false on every element the channel may not write when the channel
    ///     marks one of its own elements primary.
    /// </summary>
    /// <remarks>
    ///     WHY: RFC 7644 section 3.5.2 lets the server set <c>primary</c> to false on every other value of the list,
    ///     including the values of types the channel cannot see. An element the write moved to a type the channel
    ///     may not write stays in the body, so that <see cref="Authorize" /> refuses it.
    /// </remarks>
    /// <param name="scope">The scope of the write.</param>
    /// <param name="type">The resource type.</param>
    /// <param name="previous">The stored body.</param>
    /// <param name="desired">The body the write would store.</param>
    /// <param name="keepOmitted">
    ///     Also keeps the stored elements of a type value the channel may not write when the body sends no element of
    ///     that type, as a replacement keeps an omitted field the caller may not write.
    /// </param>
    /// <returns>Whether the desired body changed.</returns>
    internal static bool Retain(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        bool keepOmitted
    )
    {
        if (scope.ChannelFields is null)
        {
            return false;
        }

        var changed = false;
        foreach (var (schemaId, attribute) in Typed(type))
        {
            if (Types(scope, type, schemaId, attribute.Name, true) is not { } writable)
            {
                continue;
            }

            var readable = Types(scope, type, schemaId, attribute.Name, false);
            var current = List(type, desired, schemaId, attribute.Name);
            var sent = current
                    ?.Select(element => Key(TypeOf(element)))
                    .ToHashSet(StringComparer.Ordinal)
                ?? [];

            var kept = List(type, previous, schemaId, attribute.Name)
                    ?.Select((element, index) => (Element: element, Index: index))
                    .Where(pair => Conceals(readable, writable, pair.Element)
                        || (keepOmitted
                            && !Covers(writable, pair.Element)
                            && !sent.Contains(Key(TypeOf(pair.Element)))))
                    .ToList()
                ?? [];

            if (kept.Count > 0)
            {
                if (current is null)
                {
                    current = [];
                    Container(type, desired, schemaId)[attribute.Name] = current;
                }

                foreach (var (element, index) in kept)
                {
                    current.Insert(Math.Min(index, current.Count), element?.DeepClone());
                }

                changed = true;
            }

            changed |= current is not null && Demote(current, writable);
        }

        return changed;
    }

    /// <summary>
    ///     Sets <c>primary</c> to false on the elements the channel may not write when one of its writable elements
    ///     is primary.
    /// </summary>
    private static bool Demote(
        JsonArray list,
        IReadOnlySet<string> writable
    )
    {
        if (!list.Any(element => Covers(writable, element) && IsPrimary(element)))
        {
            return false;
        }

        var changed = false;
        foreach (var element in list.OfType<JsonObject>())
        {
            if (!Covers(writable, element)
                && IsPrimary(element))
            {
                element[ScimAttributeNames.Primary] = false;
                changed = true;
            }
        }

        return changed;
    }

    private static bool IsPrimary(
        JsonNode? element
    ) => element is JsonObject item
        && item[ScimAttributeNames.Primary] is JsonValue value
        && value.TryGetValue<bool>(out var primary)
        && primary;

    /// <summary>
    ///     Refuses with 403 a change of the elements of a type value the channel may not write, unless the new
    ///     elements equal the stored ones by the attribute characteristics.
    /// </summary>
    internal static void Authorize(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement after,
        ScimFilterEvaluator evaluator
    )
    {
        if (scope.ChannelFields is null)
        {
            return;
        }

        foreach (var (schemaId, attribute) in Typed(type))
        {
            if (Types(scope, type, schemaId, attribute.Name, true) is not { } writable)
            {
                continue;
            }

            var old = Groups(Member(Schema(type, before, schemaId), attribute.Name));
            var next = Groups(Member(Schema(type, after, schemaId), attribute.Name));
            foreach (var key in old.Keys.Union(next.Keys, old.Comparer))
            {
                // WHY: The server sets primary to false on values the channel may not write when the channel marks
                // its own value primary, so only a value that becomes primary counts as a write there.
                var stored = old.GetValueOrDefault(key);
                var sent = next.GetValueOrDefault(key);
                if (Writes(writable, key)
                    || (ScimReplacement.Equal(attribute, WithoutPrimary(stored), WithoutPrimary(sent), evaluator)
                        && Primaries(sent) <= Primaries(stored)))
                {
                    continue;
                }

                throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Attribute write denied.");
            }
        }
    }

    /// <summary>
    ///     Keeps the stored elements of every type value the channel may not write whose new elements equal them by
    ///     the attribute characteristics, so that an accepted equal value does not change the stored spelling.
    /// </summary>
    /// <returns>Whether the desired body changed.</returns>
    internal static bool KeepEqual(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        ScimFilterEvaluator evaluator
    )
    {
        if (scope.ChannelFields is null)
        {
            return false;
        }

        var changed = false;
        foreach (var (schemaId, attribute) in Typed(type))
        {
            if (Types(scope, type, schemaId, attribute.Name, true) is not { } writable
                || List(type, previous, schemaId, attribute.Name) is not { } stored
                || List(type, desired, schemaId, attribute.Name) is not { } current)
            {
                continue;
            }

            var old = Groups(JsonSerializer.SerializeToElement(stored));
            var next = Groups(JsonSerializer.SerializeToElement(current));
            foreach (var (key, elements) in old)
            {
                if (Writes(writable, key)
                    || !next.TryGetValue(key, out var sent)
                    || !ScimReplacement.Equal(attribute, Array(elements), Array(sent), evaluator))
                {
                    continue;
                }

                var positions = current
                    .Select((element, index) => (Element: element, Index: index))
                    .Where(pair => Key(TypeOf(pair.Element)) == key)
                    .Select(pair => pair.Index)
                    .ToArray();

                for (var i = 0; i < positions.Length; i++)
                {
                    var kept = JsonSerializer.SerializeToNode(elements[i]);
                    changed |= !JsonNode.DeepEquals(current[positions[i]], kept);
                    current[positions[i]] = kept;
                }
            }
        }

        return changed;
    }

    /// <summary>
    ///     Gets the test whether an element of a typed attribute, named by schema URI and attribute name, is one the
    ///     channel of the scope may neither read nor write, or null when the channel may access every element.
    /// </summary>
    internal static Func<string, string, JsonNode?, bool>? HiddenElements(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        if (scope.ChannelFields is null
            || !Typed(type)
                .Any(pair => Hidden(scope, type, pair.SchemaId, pair.Attribute.Name) is not null))
        {
            return null;
        }

        return (schemaId, attribute, element) => Hidden(scope, type, schemaId, attribute) is { } hidden
            && hidden(element);
    }

    /// <summary>Gets the test for elements the channel may neither read nor write, or null for none.</summary>
    private static Func<JsonNode?, bool>? Hidden(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string schemaId,
        string attribute
    )
    {
        if (Types(scope, type, schemaId, attribute, false) is not { } readable
            || Types(scope, type, schemaId, attribute, true) is not { } writable)
        {
            return null;
        }

        return element => Conceals(readable, writable, element);
    }

    /// <summary>Gets whether an element belongs to a type value the channel may neither read nor write.</summary>
    private static bool Conceals(
        IReadOnlySet<string>? readable,
        IReadOnlySet<string> writable,
        JsonNode? element
    ) => !Covers(readable, element) && !Covers(writable, element);

    private static bool Writes(
        IReadOnlySet<string> writable,
        string key
    ) => key.Length > 0 && writable.Contains(key[1..]);

    /// <summary>Groups list elements by type value; the empty key holds the elements without a text type.</summary>
    private static Dictionary<string, List<JsonElement>> Groups(
        JsonElement list
    )
    {
        var groups = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        if (list.ValueKind != JsonValueKind.Array)
        {
            return groups;
        }

        foreach (var item in list.EnumerateArray())
        {
            var typeValue = Member(item, ScimAttributeNames.Type);
            var key = Key(
                typeValue.ValueKind == JsonValueKind.String
                    ? typeValue.GetString()
                    : null);

            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups.Add(key, group);
            }

            group.Add(item);
        }

        return groups;
    }

    private static JsonElement WithoutPrimary(
        List<JsonElement>? items
    ) => items is null
        ? default
        : JsonSerializer.SerializeToElement(
            items
                .Select(item =>
                {
                    var element = JsonObject.Create(item);
                    element?.Remove(ScimAttributeNames.Primary);

                    return element;
                })
                .ToList());

    private static int Primaries(
        List<JsonElement>? items
    ) => items?.Count(item => IsPrimary(JsonObject.Create(item))) ?? 0;

    private static string Key(
        string? typeValue
    ) => typeValue is null
        ? string.Empty
        : "=" + typeValue;

    private static JsonElement Array(
        List<JsonElement>? items
    ) => items is null
        ? default
        : JsonSerializer.SerializeToElement(items);

    private static string? TypeOf(
        JsonNode? element
    ) => element is JsonObject item
        && item[ScimAttributeNames.Type] is JsonValue value
        && value.TryGetValue<string>(out var text)
            ? text
            : null;

    private static bool Remove(
        JsonArray list,
        Func<JsonNode?, bool> selected
    )
    {
        var removed = false;
        for (var index = list.Count - 1; index >= 0; index--)
        {
            if (selected(list[index]))
            {
                list.RemoveAt(index);
                removed = true;
            }
        }

        return removed;
    }

    private static JsonArray? List(
        ScimResourceTypeDefinition type,
        JsonObject document,
        string schemaId,
        string attribute
    ) => (schemaId == type.BaseSchema.Id
        ? document
        : document[schemaId] as JsonObject)?[attribute] as JsonArray;

    private static JsonObject Container(
        ScimResourceTypeDefinition type,
        JsonObject document,
        string schemaId
    )
    {
        if (schemaId == type.BaseSchema.Id)
        {
            return document;
        }

        if (document[schemaId] is not JsonObject extension)
        {
            extension = [];
            document[schemaId] = extension;
        }

        return extension;
    }

    private static JsonElement Schema(
        ScimResourceTypeDefinition type,
        JsonElement document,
        string schemaId
    ) => schemaId == type.BaseSchema.Id
        ? document
        : Member(document, schemaId);

    private static JsonElement Member(
        JsonElement value,
        string name
    ) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var member)
        ? member
        : default;
}
