namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimImportMap
{
    /// <summary>Converts a customer record into the SCIM resource of a creation, before its validation.</summary>
    /// <param name="record">The customer record.</param>
    /// <param name="refuseUnheld">
    ///     Whether a value the mapped fields cannot hold is refused, as for a REST body; a file record ignores it.
    /// </param>
    internal JsonObject CreateResource(
        JsonElement record,
        bool refuseUnheld
    )
    {
        var root = new JsonObject();
        var schemas = new JsonArray { Type.BaseSchema.Id };
        foreach (var extension in Type.Extensions.Where(extension => extension.Required))
        {
            schemas.Add(extension.Schema.Id);
        }

        root[ScimAttributeNames.Schemas] = schemas;
        foreach (var (binding, value) in Convert(record, refuseUnheld))
        {
            if (value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            var container = root;
            if (binding.Schema != Type.BaseSchema)
            {
                AddSchema(schemas, binding.Schema.Id);
                container = Object(container, binding.Schema.Id);
            }

            if (binding.Parent != binding.Target)
            {
                container = Object(container, binding.Parent.Name);
            }

            if (refuseUnheld
                && value.ValueKind == JsonValueKind.Object
                && binding.Target is { Type: ScimAttributeType.Complex, MultiValued: false })
            {
                RequireSubAttributes(binding.Target, value);
            }

            container[binding.Target.Name] = Node(value);
        }

        return root;
    }

    /// <summary>
    ///     Adds the SCIM PATCH operations that bring every mapped field to the value the customer document gives
    ///     it: a merge patch (RFC 7396) changes only the fields it names, a replacement changes every mapped field
    ///     and removes the fields it lacks.
    /// </summary>
    /// <param name="document">The customer record or merge patch.</param>
    /// <param name="replacement">Whether the document replaces the record.</param>
    /// <param name="operations">Receives the SCIM PATCH operations.</param>
    /// <param name="refuseUnheld">
    ///     Whether a value the mapped fields cannot hold is refused, as for a REST body; a file record ignores it.
    /// </param>
    /// <param name="canReadField">
    ///     The fields the channel can see, by schema and attribute path, or null when every mapped field is visible. A
    ///     field the channel cannot see is ignored, and a replacement keeps its value.
    /// </param>
    internal void AddOperations(
        JsonElement document,
        bool replacement,
        JsonArray operations,
        bool refuseUnheld,
        Func<string, string, bool>? canReadField
    )
    {
        foreach (var binding in _fields.Where(binding => canReadField is null || Visible(binding, canReadField)))
        {
            var effect = ScimMergePatch.Read(document, binding.Field.SourcePath, out var input, refuseUnheld);
            if (effect == ScimMergePatch.Effect.Kept)
            {
                if (!replacement)
                {
                    continue;
                }

                effect = ScimMergePatch.Effect.Removed;
            }

            var path = PatchPath(binding);
            if (effect == ScimMergePatch.Effect.Removed)
            {
                operations.Add(Operation(ScimPatchOperations.Remove, path, null));

                continue;
            }

            var value = ConvertValue(binding, input);
            if (value.ValueKind == JsonValueKind.Null)
            {
                operations.Add(Operation(ScimPatchOperations.Remove, path, null));
            }
            else if (value.ValueKind == JsonValueKind.Object
                && binding.Target is { Type: ScimAttributeType.Complex, MultiValued: false })
            {
                if (refuseUnheld)
                {
                    RequireSubAttributes(binding.Target, value);
                }

                AddComplexOperations(operations, path, value, replacement);
            }
            else
            {
                operations.Add(Operation(ScimPatchOperations.Replace, path, value));
            }
        }
    }

    /// <summary>
    ///     Writes the value of every mapped field without a conversion from the SCIM resource into the customer
    ///     record.
    /// </summary>
    /// <remarks>A conversion only runs from the customer format to SCIM, so a converted field is write-only.</remarks>
    internal void Render(
        JsonObject resource,
        JsonObject record
    )
    {
        foreach (var binding in _fields.Where(binding => binding.Field.Convert is null))
        {
            var container = binding.Schema == Type.BaseSchema
                ? resource
                : Member(resource, binding.Schema.Id) as JsonObject;

            var value = Member(container, binding.Parent.Name);
            if (binding.Parent != binding.Target)
            {
                value = Member(value as JsonObject, binding.Target.Name);
            }

            if (value is not null)
            {
                Place(record, binding.Field.SourcePath, value.DeepClone());
            }
        }
    }

    /// <summary>Sets the value at a customer path, creating objects and arrays on the way.</summary>
    internal static void Place(
        JsonObject record,
        ImmutableArray<string> path,
        JsonNode value
    )
    {
        JsonNode container = record;
        for (var index = 0; index < path.Length; index++)
        {
            var segment = path[index];
            var last = index == path.Length - 1;
            var next = last
                ? value
                : ScimJsonInput.TryParseArrayIndex(path[index + 1], out _)
                    ? new JsonArray()
                    : new JsonObject();

            if (container is JsonArray array
                && ScimJsonInput.TryParseArrayIndex(segment, out var position))
            {
                while (array.Count <= position)
                {
                    array.Add(null);
                }

                container = last
                    ? array[position] = next
                    : array[position] ??= next;
            }
            else if (container is JsonObject parent)
            {
                container = last
                    ? parent[segment] = next
                    : parent[segment] ??= next;
            }
            else
            {
                return;
            }
        }
    }

    private static void AddComplexOperations(
        JsonArray operations,
        string path,
        JsonElement value,
        bool replacement
    )
    {
        // WHY: A SCIM replace of a complex attribute merges the supplied sub-attributes, so a replacement first
        // removes the whole value and a merge removes only the sub-attributes the document sets to null.
        if (replacement)
        {
            operations.Add(Operation(ScimPatchOperations.Remove, path, null));
        }

        var assigned = new JsonObject();
        foreach (var member in value.EnumerateObject())
        {
            if (member.Value.ValueKind == JsonValueKind.Null)
            {
                if (!replacement)
                {
                    operations.Add(Operation(ScimPatchOperations.Remove, path + "." + member.Name, null));
                }
            }
            else
            {
                assigned[member.Name] = Node(member.Value);
            }
        }

        if (assigned.Count > 0)
        {
            operations.Add(
                new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
                    [ScimMessageMembers.Path] = path,
                    [ScimMessageMembers.Value] = assigned,
                });
        }
    }

    private string PatchPath(
        Binding binding
    ) => (binding.Schema == Type.BaseSchema
            ? string.Empty
            : binding.Schema.Id + ":")
        + binding.Parent.Name
        + (binding.Parent == binding.Target
            ? string.Empty
            : "." + binding.Target.Name);

    private static JsonObject Operation(
        string op,
        string path,
        JsonElement? value
    )
    {
        var operation = new JsonObject
        {
            [ScimMessageMembers.Op] = op,
            [ScimMessageMembers.Path] = path,
        };

        if (value is { } assigned)
        {
            operation[ScimMessageMembers.Value] = Node(assigned);
        }

        return operation;
    }

    private static bool Visible(
        Binding binding,
        Func<string, string, bool> canReadField
    ) => canReadField(binding.Schema.Id, binding.Parent.Name)
        && (binding.Parent == binding.Target
            || canReadField(binding.Schema.Id, binding.Parent.Name + "." + binding.Target.Name));

    /// <summary>
    ///     Refuses a member of a complex value that is not null and names no sub-attribute of the target.
    /// </summary>
    /// <remarks>
    ///     WHY: The SCIM layer ignores an unknown sub-attribute, so the record would drop the member silently.
    /// </remarks>
    private static void RequireSubAttributes(
        ScimAttributeDefinition target,
        JsonElement value
    )
    {
        if (value
            .EnumerateObject()
            .Any(member => member.Value.ValueKind != JsonValueKind.Null
                && target.SubAttributes.All(sub => !string.Equals(
                    sub.Name,
                    member.Name,
                    StringComparison.OrdinalIgnoreCase))))
        {
            throw ScimRestRecordShape.Unheld();
        }
    }

    /// <summary>Copies a converted value into a node, refusing a value nested deeper than a SCIM body may be.</summary>
    private static JsonNode? Node(
        JsonElement value
    )
    {
        try
        {
            return JsonNode.Parse(JsonMarshal.GetRawUtf8Value(value));
        }
        catch (JsonException)
        {
            throw Invalid();
        }
    }

    private static void AddSchema(
        JsonArray schemas,
        string schema
    )
    {
        if (schemas.All(existing => existing?.GetValue<string>() != schema))
        {
            schemas.Add(schema);
        }
    }

    private static JsonNode? Member(
        JsonObject? container,
        string name
    ) => container?.FirstOrDefault(member => string.Equals(member.Key, name, StringComparison.OrdinalIgnoreCase))
        .Value;
}
