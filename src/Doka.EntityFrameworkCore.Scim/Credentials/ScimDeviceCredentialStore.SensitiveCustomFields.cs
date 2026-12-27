namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    private static readonly ConditionalWeakTable<ScimResourceTypeDefinition, CustomDescriptorState>
        s_customDescriptors = new();

    private static Dictionary<string, CustomField> CustomFields(
        ScimResourceTypeDefinition type,
        JsonObject body
    )
    {
        var result = new Dictionary<string, CustomField>(StringComparer.Ordinal);
        Scan(type.BaseSchema, body, "");
        foreach (var extension in type.Extensions)
        {
            if (body[extension.Schema.Id] is JsonObject container)
            {
                Scan(extension.Schema, container, extension.Schema.Id);
            }
        }

        return result;

        void Scan(
            ScimSchemaDefinition schema,
            JsonObject root,
            string prefix
        )
        {
            var pending =
                new Stack<(ScimAttributeDefinition Definition, JsonObject Owner, string Path, string Instance)>();

            foreach (var field in schema.Attributes)
            {
                pending.Push((field, root, field.Name, "/" + field.Name));
            }

            while (pending.TryPop(out var item))
            {
                var field = item.Definition;
                if (field.RequiresProtectedStorage)
                {
                    if (field.Returned != ScimReturned.Never
                        && field.Mutability != ScimMutability.WriteOnly
                        && !IsKnownReturnable(schema.Id, field))
                    {
                        result.Add(
                            prefix + item.Instance,
                            new CustomField(schema, field, item.Path, item.Instance, item.Owner));
                    }

                    continue;
                }

                if (field.Type != ScimAttributeType.Complex)
                {
                    continue;
                }

                if (item.Owner[field.Name] is JsonArray array)
                {
                    for (var i = 0; i < array.Count; ++i)
                    {
                        if (array[i] is JsonObject entry)
                        {
                            Add(entry, item.Instance + "/" + i.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                }
                else if (item.Owner[field.Name] is JsonObject entry)
                {
                    Add(entry, item.Instance);
                }

                void Add(
                    JsonObject entry,
                    string ownerPath
                )
                {
                    foreach (var child in field.SubAttributes)
                    {
                        pending.Push((child, entry, item.Path + "." + child.Name, ownerPath + "/" + child.Name));
                    }
                }
            }
        }
    }

    private bool MayReadCustom(
        ScimProvisioningScope scope,
        string id,
        CustomField field,
        Func<string, string, bool>? ordinary
    )
    {
        for (var offset = 0;;)
        {
            var end = field.Path.IndexOf('.', offset);
            var ancestor = end < 0
                ? field.Path
                : field.Path[..end];

            if (!scope.CanReadField(field.Schema.Id, ancestor)
                || _customDisclosure?.CanRead(scope, id, field.Schema.Id, ancestor) != true
                || ordinary?.Invoke(field.Schema.Id, ancestor) == false)
            {
                return false;
            }

            if (end < 0)
            {
                return true;
            }

            offset = end + 1;
        }
    }

    private void ReleaseCustom(
        ScimProvisioningScope scope,
        string id,
        CustomField field,
        JsonNode value,
        Func<string, string, bool>? ordinary
    )
    {
        var pending = new Stack<(ScimAttributeDefinition Attribute, string Path, JsonNode Value)>();
        pending.Push((field.Attribute, field.Path, value));
        while (pending.TryPop(out var item))
        {
            CustomDisclosure.Record(scope, id, field.Schema.Id, item.Path);
            if (item.Attribute.Type != ScimAttributeType.Complex)
            {
                continue;
            }

            if (item.Value is JsonObject obj)
            {
                Trim(obj);
            }
            else if (item.Value is JsonArray array)
            {
                foreach (var element in array.OfType<JsonObject>())
                {
                    Trim(element);
                }
            }

            void Trim(
                JsonObject container
            )
            {
                foreach (var child in container.ToArray())
                {
                    var path = item.Path + "." + child.Key;
                    if (!item.Attribute.TryGetSubAttribute(child.Key, out var descriptor)
                        || descriptor.Returned == ScimReturned.Never
                        || descriptor.Mutability == ScimMutability.WriteOnly
                        || !scope.CanReadField(field.Schema.Id, path)
                        || !CustomDisclosure.CanRead(scope, id, field.Schema.Id, path)
                        || ordinary?.Invoke(field.Schema.Id, path) == false)
                    {
                        container.Remove(child.Key);
                    }
                    else if (child.Value is not null)
                    {
                        pending.Push((descriptor, path, child.Value));
                    }
                }
            }
        }

        field.Parent[field.Attribute.Name] = value;
    }

    internal static bool HasCustomFields(
        ScimResourceTypeDefinition type
    ) => s_customDescriptors.GetValue(
            type,
            static definition =>
            {
                foreach (var schema in definition
                    .Extensions
                    .Select(item => item.Schema)
                    .Prepend(definition.BaseSchema))
                {
                    var pending = new Stack<ScimAttributeDefinition>(schema.Attributes);
                    while (pending.TryPop(out var field))
                    {
                        if (field.RequiresProtectedStorage)
                        {
                            if (StoresReturnable(field)
                                && !IsKnownReturnable(schema.Id, field))
                            {
                                return new CustomDescriptorState(true);
                            }

                            continue;
                        }

                        foreach (var child in field.SubAttributes)
                        {
                            pending.Push(child);
                        }
                    }
                }

                return new CustomDescriptorState(false);
            })
        .Present;

    /// <summary>
    ///     Returns the final fields of a write without the custom values the protected store keeps: the only body the
    ///     attribute rows are built from.
    /// </summary>
    internal static JsonElement OrdinaryBody(
        ScimResourceTypeDefinition type,
        JsonElement fields
    )
    {
        if (!HasCustomFields(type))
        {
            return fields;
        }

        var body = ScimJsonValues.Required<JsonObject>(fields);
        foreach (var field in CustomFields(type, body)
            .Values)
        {
            field.Parent.Remove(field.Attribute.Name);
        }

        return JsonSerializer.SerializeToElement(body);
    }

    private sealed record CustomField(
        ScimSchemaDefinition Schema,
        ScimAttributeDefinition Attribute,
        string Path,
        string Instance,
        JsonObject Parent
    )
    {
        internal Field Storage => new(Schema.Id, "$custom:" + Instance);
        internal JsonNode? Value => Parent[Attribute.Name];
    }

    private sealed record CustomDescriptorState(bool Present);
}
