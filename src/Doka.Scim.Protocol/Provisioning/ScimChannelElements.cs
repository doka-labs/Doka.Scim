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
    internal static void Retain(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        bool keepOmitted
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

            var readable = Types(scope, type, schemaId, attribute.Name, false);
            var current = List(type, desired, schemaId, attribute.Name);
            var sent = current
                    ?.Select(element => Key(attribute, TypeOf(element)))
                    .ToHashSet(StringComparer.Ordinal)
                ?? [];

            var kept = List(type, previous, schemaId, attribute.Name)
                    ?.Select((element, index) => (Element: element, Index: index))
                    .Where(pair => Conceals(readable, writable, pair.Element)
                        || (keepOmitted
                            && !Covers(writable, pair.Element)
                            && !sent.Contains(Key(attribute, TypeOf(pair.Element)))))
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
            }

            if (current is not null)
            {
                Demote(current, writable);
            }
        }
    }

    /// <summary>
    ///     Sets <c>primary</c> to false on the elements the channel may not write when one of its writable elements
    ///     is primary.
    /// </summary>
    private static void Demote(
        JsonArray list,
        IReadOnlySet<string> writable
    )
    {
        if (!list.Any(element => Covers(writable, element) && IsPrimary(element)))
        {
            return;
        }

        foreach (var element in list.OfType<JsonObject>())
        {
            if (!Covers(writable, element)
                && IsPrimary(element))
            {
                element[ScimAttributeNames.Primary] = false;
            }
        }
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

            var old = GroupByType(
                attribute,
                Schema(type, before, schemaId)
                    .MemberOrDefault(attribute.Name));

            var next = GroupByType(
                attribute,
                Schema(type, after, schemaId)
                    .MemberOrDefault(attribute.Name));

            var demoted = Demoted(writable, next);
            foreach (var key in old.Keys.Union(next.Keys, old.Comparer))
            {
                if (!Writes(writable, key)
                    && !SameGroup(
                        attribute,
                        old.GetValueOrDefault(key),
                        next.GetValueOrDefault(key),
                        demoted,
                        evaluator))
                {
                    throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Attribute write denied.");
                }
            }
        }
    }

    /// <summary>Gets whether the channel marks one of its own elements primary.</summary>
    private static bool Demoted(
        IReadOnlySet<string> writable,
        Dictionary<string, List<JsonElement>> groups
    ) => groups.Any(group => Writes(writable, group.Key) && group.Value.Exists(IsPrimary));

    /// <summary>
    ///     Compares the stored and the new elements of a type value the channel may not write.
    /// </summary>
    /// <remarks>
    ///     WHY: The server sets primary to false on these elements when the channel marks its own element primary, so
    ///     only then may the marker be missing. An absent marker and false mean the same.
    /// </remarks>
    private static bool SameGroup(
        ScimAttributeDefinition attribute,
        List<JsonElement>? stored,
        List<JsonElement>? sent,
        bool demoted,
        ScimFilterEvaluator evaluator
    ) => !(demoted && sent?.Exists(IsPrimary) == true)
        && ScimValueEquality.Equal(attribute, WithPrimary(stored, !demoted), WithPrimary(sent, !demoted), evaluator);

    /// <summary>
    ///     Keeps the stored elements of every type value the channel may not write whose new elements equal them by
    ///     the attribute characteristics, so that an accepted equal value does not change the stored spelling.
    /// </summary>
    internal static void KeepEqual(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        ScimFilterEvaluator evaluator,
        ScimRestoredFields restored
    )
    {
        if (scope.ChannelFields is null)
        {
            return;
        }

        foreach (var (schemaId, attribute) in Typed(type))
        {
            if (Types(scope, type, schemaId, attribute.Name, true) is not { } writable
                || List(type, previous, schemaId, attribute.Name) is not { } stored
                || List(type, desired, schemaId, attribute.Name) is not { } current)
            {
                continue;
            }

            var old = GroupByType(attribute, JsonSerializer.SerializeToElement(stored));
            var next = GroupByType(attribute, JsonSerializer.SerializeToElement(current));
            var demoted = Demoted(writable, next);
            var kept = old
                .Where(group => !Writes(writable, group.Key)
                    && next.TryGetValue(group.Key, out var sent)
                    && SameGroup(attribute, group.Value, sent, demoted, evaluator))
                .Select(group => group.Key)
                .ToHashSet(StringComparer.Ordinal);

            if (kept.Count > 0)
            {
                var sent = current.DeepClone();
                Restore(attribute, stored, current, kept.Contains);
                restored.Add(schemaId, attribute, current, sent);
                Demote(current, writable);
            }
        }
    }

    /// <summary>
    ///     Puts the stored elements of the selected type values back into the places their equal elements hold in the
    ///     new list, in their stored order. Every other element keeps its place.
    /// </summary>
    internal static void Restore(
        ScimAttributeDefinition attribute,
        JsonArray stored,
        JsonArray current,
        Func<string, bool> selected
    )
    {
        var elements = stored
            .Where(element => selected(Key(attribute, TypeOf(element))))
            .ToList();

        var positions = Enumerable
            .Range(0, current.Count)
            .Where(index => selected(Key(attribute, TypeOf(current[index]))))
            .ToList();

        if (elements.Count != positions.Count)
        {
            throw new InvalidOperationException("The kept elements of a list do not match the stored ones.");
        }

        foreach (var (element, position) in elements.Zip(positions))
        {
            current[position] = element?.DeepClone();
        }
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
    /// <remarks>
    ///     WHY: The keys follow caseExact of the <c>type</c> sub-attribute, as the grants per type value do, so that
    ///     another case of the same type value is no other group.
    /// </remarks>
    internal static Dictionary<string, List<JsonElement>> GroupByType(
        ScimAttributeDefinition attribute,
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
            var typeValue = item.MemberOrDefault(ScimAttributeNames.Type);
            var key = Key(
                attribute,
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

    /// <summary>Returns the elements with the marker of a primary element, or without any marker.</summary>
    private static JsonElement WithPrimary(
        List<JsonElement>? items,
        bool keep
    ) => items is null
        ? default
        : JsonSerializer.SerializeToElement(
            items
                .Select(item =>
                {
                    var element = JsonObject.Create(item);
                    if (!keep
                        || !IsPrimary(item))
                    {
                        element?.Remove(ScimAttributeNames.Primary);
                    }

                    return element;
                })
                .ToList());

    private static bool IsPrimary(
        JsonElement element
    ) => element.MemberOrDefault(ScimAttributeNames.Primary)
            .ValueKind
        == JsonValueKind.True;

    /// <summary>Gets the path of a field without its type value.</summary>
    internal static string AttributePath(
        string path
    ) => path.IndexOf('[', StringComparison.Ordinal) is var bracket and >= 0
        ? path[..bracket]
        : path;

    /// <summary>Gets the path of the field that holds the elements of a group, given the key of the group.</summary>
    internal static string FieldPath(
        ScimAttributeDefinition attribute,
        string key
    ) => key.Length == 0
        ? attribute.Name
        : attribute.Name + "[type eq " + JsonSerializer.Serialize(key[1..]) + "]";

    /// <summary>Gets the key of the group a type value belongs to; the empty key stands for no type.</summary>
    internal static string Key(
        ScimAttributeDefinition attribute,
        string? typeValue
    )
    {
        if (typeValue is null)
        {
            return string.Empty;
        }

        return attribute.TryGetSubAttribute(ScimAttributeNames.Type, out var type) && type.CaseExact == true
            ? "=" + typeValue
            : "=" + typeValue.ToLowerInvariant();
    }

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
        : document.MemberOrDefault(schemaId);
}
