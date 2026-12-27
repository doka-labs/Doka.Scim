namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     The state a complete file gives the fields of its channel on one resource: the fields it clears, and lists of
///     which it states only the elements of its own type values.
/// </summary>
/// <remarks>
///     WHY: Another channel of the same rank can take over a field between the plan of a run and its write, even with
///     an identical value that leaves the revision alone. Only the origin stored right now decides, so the store
///     derives the removals inside the write transaction. It also does so because a selector such as
/// <c>emails[type eq "work"]</c> in a request body needs the right to read the list, which a file channel may lack.
/// </remarks>
internal sealed class ScimOwnFields
{
    private readonly IReadOnlyCollection<ScimChannelField> _cleared;

    internal ScimOwnFields(
        IReadOnlyCollection<ScimChannelField> cleared
    )
    {
        _cleared = cleared;
    }

    /// <summary>Gets whether the write clears no field.</summary>
    internal bool IsEmpty => _cleared.Count == 0;

    /// <summary>
    ///     Gets how many planned fields the last attempt of the write left alone because another writer holds them.
    /// </summary>
    internal int Kept { get; private set; }

    /// <summary>
    ///     Adds the removals of the planned fields whose stored value the channel still wrote, and limits the
    ///     replacement of a list with type values to the values it sends.
    /// </summary>
    /// <param name="type">The resource type.</param>
    /// <param name="operations">The operations of the record, which only assign values.</param>
    /// <param name="stored">The canonical stored resource.</param>
    /// <param name="isOwn">Gets whether the channel wrote the stored value of a field.</param>
    /// <param name="memberType">Gets the resource type of a Group member the record names, or null.</param>
    internal ImmutableArray<ScimPatchOperation> Rewrite(
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimPatchOperation> operations,
        JsonElement stored,
        Func<ScimChannelField, bool> isOwn,
        Func<string, string?> memberType
    )
    {
        var assigned = ScimChannelFieldChanges
            .Read(type, default, stored)
            .Where(field => field.Writable)
            .ToList();

        var planned = assigned
            .Where(field => _cleared.Contains(field.Field))
            .ToList();

        var cleared = planned
            .Where(field => isOwn(field.Field))
            .ToList();

        // WHY: The store repeats an attempt after a conflict, so the count is set and never added up.
        Kept = planned.Count - cleared.Count;
        var result = ImmutableArray.CreateBuilder<ScimPatchOperation>();
        foreach (var operation in operations)
        {
            if (operation is not { Action: ScimPatchAction.Replace, Assignments: [var assignment] }
                || assignment is not { Path: { Selector: null, Child: null }, Value.ValueKind: JsonValueKind.Array }
                || !ScimChannelElements.IsTyped(assignment.Path.Parent))
            {
                result.Add(operation);
                continue;
            }

            var list = new TypedList(type, assignment, assigned, memberType);

            cleared.RemoveAll(list.Sends);
            if (list.IsComplete(cleared))
            {
                cleared.RemoveAll(list.Holds);
                result.Add(operation);
            }
            else
            {
                result.AddRange(Parse(type, list.Operations()));
            }
        }

        result.InsertRange(0, Parse(type, Removals(type, assigned, cleared)));

        return result.ToImmutable();
    }

    /// <summary>Lists the removals of the cleared fields, as one removal if nothing else holds the attribute.</summary>
    private static JsonArray Removals(
        ScimResourceTypeDefinition type,
        List<ScimChannelFieldChange> assigned,
        List<ScimChannelFieldChange> cleared
    )
    {
        var operations = new JsonArray();
        foreach (var attribute in cleared.GroupBy(AttributeOf))
        {
            var held = assigned
                .Where(field => AttributeOf(field) == attribute.Key)
                .ToList();

            if (attribute.Count() == held.Count)
            {
                operations.Add(Operation(ScimPatchOperations.Remove, Path(type, attribute.Key), null));
                continue;
            }

            foreach (var field in attribute)
            {
                operations.Add(Operation(ScimPatchOperations.Remove, Selector(type, field, held), null));
            }
        }

        return operations;
    }

    private static (string SchemaId, string Name) AttributeOf(
        ScimChannelFieldChange field
    ) => (field.Field.SchemaId, field.TypeKey is null && field.Field.Path.Contains('.', StringComparison.Ordinal)
        ? field.Field.Path[..field.Field.Path.IndexOf('.', StringComparison.Ordinal)]
        : ScimChannelElements.AttributePath(field.Field.Path));

    /// <summary>Gets the PATCH path of exactly one field, given every stored field of its attribute.</summary>
    private static string Selector(
        ScimResourceTypeDefinition type,
        ScimChannelFieldChange field,
        List<ScimChannelFieldChange> held
    )
    {
        var path = Path(type, (field.Field.SchemaId, field.Field.Path));
        if (field.TypeKey is not "")
        {
            return path;
        }

        // WHY: The pr operator also fails for an empty text, which is a type value of its own.
        return path
            + (held.Exists(other => other.TypeKey == "=")
                ? "[not (type pr) and not (type eq \"\")]"
                : "[not (type pr)]");
    }

    private static string Path(
        ScimResourceTypeDefinition type,
        (string SchemaId, string Name) attribute
    ) => attribute.SchemaId == type.BaseSchema.Id
        ? attribute.Name
        : attribute.SchemaId + ":" + attribute.Name;

    private static JsonObject Operation(
        string op,
        string path,
        JsonNode? value
    )
    {
        var operation = new JsonObject
        {
            [ScimMessageMembers.Op] = op,
            [ScimMessageMembers.Path] = path,
        };

        if (value is not null)
        {
            operation[ScimMessageMembers.Value] = value;
        }

        return operation;
    }

    private static ImmutableArray<ScimPatchOperation> Parse(
        ScimResourceTypeDefinition type,
        JsonArray operations
    ) => operations.Count == 0
        ? []
        : ScimPatchParser.ParseElement(
            JsonSerializer.SerializeToElement(
                new JsonObject
                {
                    [ScimAttributeNames.Schemas] = new JsonArray { ScimMessageUris.PatchOp },
                    [ScimMessageMembers.Operations] = operations,
                }),
            type,
            maximumOperations: int.MaxValue);

    /// <summary>The replacement of a list whose elements belong to type values, next to the stored elements.</summary>
    private sealed class TypedList
    {
        private readonly ScimPatchAssignment _assignment;
        private readonly bool _members;
        private readonly Dictionary<string, List<JsonObject>> _sent;
        private readonly List<ScimChannelFieldChange> _stored;
        private readonly ScimResourceTypeDefinition _type;

        internal TypedList(
            ScimResourceTypeDefinition type,
            ScimPatchAssignment assignment,
            List<ScimChannelFieldChange> assigned,
            Func<string, string?> memberType
        )
        {
            _type = type;
            _assignment = assignment;
            var list = assignment.Path.Parent;
            _members = assignment.Path.SchemaId == ScimIdentitySchemas.Group.Id
                && list.Name == ScimAttributeNames.Members;

            _stored = assigned
                .Where(Holds)
                .ToList();

            _sent = assignment
                .Value
                .EnumerateArray()
                .Select(element => Canonical(list, element))
                .GroupBy(
                    element => ScimChannelElements.Key(
                        list,
                        Text(element, ScimAttributeNames.Type)
                        ?? (_members && Text(element, ScimAttributeNames.Value) is { } id
                            ? memberType(id)
                            : null)),
                    StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        }

        internal bool Holds(
            ScimChannelFieldChange field
        ) => field.TypeKey is not null
            && field.Field.SchemaId == _assignment.Path.SchemaId
            && field.Definition == _assignment.Path.Parent;

        internal bool Sends(
            ScimChannelFieldChange field
        ) => Holds(field) && _sent.ContainsKey(field.TypeKey ?? string.Empty);

        /// <summary>Gets whether the replacement leaves no stored element of another writer behind.</summary>
        internal bool IsComplete(
            List<ScimChannelFieldChange> cleared
        ) => _stored.TrueForAll(field => Sends(field) || cleared.Contains(field));

        /// <summary>Lists the operations that replace the sent type values and leave every other one alone.</summary>
        internal JsonArray Operations()
        {
            var path = Path(_type, (_assignment.Path.SchemaId, _assignment.Path.Parent.Name));
            var operations = new JsonArray();

            // WHY: An unchanged type value is only added again, which changes nothing, so that the elements keep their
            // places and a repeated file writes nothing.
            foreach (var field in _stored.Where(field => Sends(field) && !IsUnchanged(field)))
            {
                operations.Add(Operation(ScimPatchOperations.Remove, Selector(_type, field, _stored), null));
            }

            operations.Add(Operation(ScimPatchOperations.Add, path, JsonSerializer.SerializeToNode(_assignment.Value)));

            return operations;
        }

        private bool IsUnchanged(
            ScimChannelFieldChange field
        )
        {
            var sent = _sent[field.TypeKey ?? string.Empty];
            var stored = field
                .After
                .EnumerateArray()
                .Select(element => Canonical(_assignment.Path.Parent, element))
                .ToList();

            // WHY: A member is its value; the store derives its type and its reference.
            return _members
                ? stored
                    .Select(element => Text(element, ScimAttributeNames.Value))
                    .ToHashSet(StringComparer.Ordinal)
                    .SetEquals(sent.Select(element => Text(element, ScimAttributeNames.Value)))
                : stored.Count == sent.Count
                && stored
                    .Zip(sent)
                    .All(pair => JsonNode.DeepEquals(pair.First, pair.Second));
        }

        /// <summary>Copies an element under the attribute names of its schema, without null members.</summary>
        private static JsonObject Canonical(
            ScimAttributeDefinition list,
            JsonElement element
        )
        {
            var result = new JsonObject();
            if (element.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var member in element
                .EnumerateObject()
                .Where(member => member.Value.ValueKind != JsonValueKind.Null))
            {
                result[list.TryGetSubAttribute(member.Name, out var child)
                    ? child.Name
                    : member.Name] = JsonSerializer.SerializeToNode(member.Value);
            }

            return result;
        }

        private static string? Text(
            JsonObject element,
            string name
        ) => element[name] is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;
    }
}
