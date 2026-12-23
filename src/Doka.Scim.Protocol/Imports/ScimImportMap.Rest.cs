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

            if (refuseUnheld)
            {
                RequireSubAttributes(binding, value, null);
            }

            container[binding.Target.Name] = Node(value);
        }

        return root;
    }

    /// <summary>
    ///     Builds the SCIM resource of a replacement: the stored resource without the values of the mapped fields,
    ///     with the values of the record. Every attribute outside the mapping keeps its stored value.
    /// </summary>
    /// <param name="stored">The stored resource as the channel sees it.</param>
    /// <param name="created">The SCIM resource of the record, as <see cref="CreateResource" /> builds it.</param>
    internal JsonObject Replace(
        JsonObject stored,
        JsonObject created
    )
    {
        var result = stored
            .DeepClone()
            .AsObject();

        foreach (var binding in _fields)
        {
            var container = binding.Schema == Type.BaseSchema
                ? result
                : Member(result, binding.Schema.Id) as JsonObject;

            if (binding.Parent == binding.Target)
            {
                Remove(container, binding.Parent.Name);
            }
            else
            {
                Remove(Member(container, binding.Parent.Name) as JsonObject, binding.Target.Name);
            }
        }

        Merge(result, created);
        RemoveStaleReferences(stored, result);

        return result;
    }

    /// <summary>
    ///     Removes the carried-over <c>$ref</c> of a reference whose mapped identifier the record changes.
    /// </summary>
    private void RemoveStaleReferences(
        JsonObject stored,
        JsonObject result
    )
    {
        foreach (var (schemaId, attribute) in ReferencesByValue)
        {
            if (Container(stored, schemaId)?[attribute] is JsonObject before
                && Container(result, schemaId)?[attribute] is JsonObject after
                && ScimKeptValues.ChangesValue(before, after))
            {
                after.Remove(ScimAttributeNames.Ref);
            }
        }
    }

    private JsonObject? Container(
        JsonObject resource,
        string schemaId
    ) => schemaId == Type.BaseSchema.Id
        ? resource
        : resource[schemaId] as JsonObject;

    /// <summary>
    ///     Adds the SCIM PATCH operations that bring every mapped field to the value the customer document gives
    ///     it: a merge patch (RFC 7396) changes only the fields it names, a replacement changes every mapped field
    ///     and removes the fields it lacks.
    /// </summary>
    /// <param name="document">The customer record or merge patch.</param>
    /// <param name="replacement">Whether the document replaces the record.</param>
    /// <param name="operations">Receives the SCIM PATCH operations.</param>
    /// <param name="access">
    ///     The fields that exist for the channel of a REST body, which refuses every other value; or null for a file
    ///     record, which ignores a value the mapped fields cannot hold.
    /// </param>
    /// <exception cref="ScimProtocolException">Status 400 for a value the channel record cannot hold.</exception>
    internal void AddOperations(
        JsonElement document,
        bool replacement,
        JsonArray operations,
        ScimRestFieldAccess? access
    )
    {
        if (access is not null)
        {
            RequireExisting(document, access);
        }

        foreach (var binding in _fields.Where(binding => access is null || Visible(binding, access.Exists)))
        {
            var effect = ScimMergePatch.Read(document, binding.Field.SourcePath, out var input, access is not null);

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
            if (access is not null)
            {
                RequireSubAttributes(binding, value, access);
            }

            if (value.ValueKind == JsonValueKind.Null)
            {
                operations.Add(Operation(ScimPatchOperations.Remove, path, null));
            }
            else if (value.ValueKind == JsonValueKind.Object
                && binding.Target is { Type: ScimAttributeType.Complex, MultiValued: false })
            {
                AddComplexOperations(operations, path, value, replacement, name => Holds(binding, name, access));
            }
            else
            {
                operations.Add(Operation(ScimPatchOperations.Replace, path, value));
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
        bool replacement,
        Func<string, bool> holds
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
                // WHY: The record lacks a member it cannot hold, so null for it has nothing to remove.
                // https://www.rfc-editor.org/rfc/rfc7396#section-2
                if (!replacement
                    && holds(member.Name))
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

    /// <summary>Removes a member by its case-insensitive name.</summary>
    private static void Remove(
        JsonObject? container,
        string name
    )
    {
        if (container?.FirstOrDefault(member => string.Equals(member.Key, name, StringComparison.OrdinalIgnoreCase))
                .Key is { } key)
        {
            container.Remove(key);
        }
    }

    /// <summary>
    ///     Writes the members of the source into the target: objects merge member by member, the schemas join, and
    ///     any other value replaces the stored one.
    /// </summary>
    internal static void Merge(
        JsonObject target,
        JsonObject source
    )
    {
        foreach (var (name, value) in source.ToArray())
        {
            var existing = target.FirstOrDefault(member => string.Equals(
                    member.Key,
                    name,
                    StringComparison.OrdinalIgnoreCase))
                .Key;

            if (name == ScimAttributeNames.Schemas
                && existing is not null
                && target[existing] is JsonArray schemas)
            {
                foreach (var schema in (value as JsonArray ?? []).Select(item => item?.GetValue<string>()))
                {
                    if (schema is not null)
                    {
                        AddSchema(schemas, schema);
                    }
                }
            }
            else if (existing is not null
                && target[existing] is JsonObject stored
                && value is JsonObject assigned)
            {
                Merge(stored, assigned);
            }
            else
            {
                target[existing ?? name] = value?.DeepClone();
            }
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
