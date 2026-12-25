namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    internal static void ValidateServerList(
        ScimResourceTypeDefinition type,
        JsonElement desired,
        IReadOnlyDictionary<string, JsonElement> privateValues,
        ScimFilterEvaluator evaluator
    )
    {
        Check(type.BaseSchema, desired, "");
        foreach (var extension in type.Extensions)
        {
            var schema = extension.Schema;
            if (desired.TryGetProperty(schema.Id, out var owner))
            {
                Check(schema, owner, "/" + ScimJsonPointer.Escape(schema.Id));
            }
        }

        void Check(
            ScimSchemaDefinition schema,
            JsonElement owner,
            string prefix
        )
        {
            if (!IsCustomSchema(schema))
            {
                return;
            }

            foreach (var list in schema.Attributes)
            {
                if (!list.MultiValued
                    || list.Type != ScimAttributeType.Complex
                    || !HasPrivateListComponent(list)
                    || (!ScimMultiValueIdentity.HasServerAssignedKey(schema.Id, list) && !HasServerPrimary(list)))
                {
                    continue;
                }

                var path = prefix + "/" + list.Name;
                if (!privateValues.TryGetValue(path, out var value))
                {
                    owner.TryGetProperty(list.Name, out value);
                }

                if (value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var merged = value.Deserialize<JsonArray>()
                    ?? throw new InvalidOperationException("The list value is an array.");

                for (var index = 0; index < merged.Count; index++)
                {
                    var item = merged[index] as JsonObject
                        ?? throw new InvalidOperationException("A bound complex list element is an object.");

                    var entryPath = path + "/" + index.ToString(CultureInfo.InvariantCulture);
                    foreach (var child in list.SubAttributes)
                    {
                        if (IsListComponent(child)
                            && child.RequiresProtectedStorage
                            && privateValues.TryGetValue(entryPath + "/" + child.Name, out var actual))
                        {
                            item[child.Name] = JsonValue.Create(actual);
                        }
                    }
                }

                ValidateAssignedList(schema.Id, list, JsonSerializer.SerializeToElement(merged), evaluator);
            }
        }
    }

    private static bool HasPrivateListComponent(
        ScimAttributeDefinition field
    ) => field.SubAttributes.Any(static part => part.RequiresProtectedStorage && IsListComponent(part));

    private static bool IsListComponent(
        ScimAttributeDefinition field
    ) => field.Name.Equals(ScimAttributeNames.Type, StringComparison.OrdinalIgnoreCase)
        || field.Name.Equals(ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase)
        || (field.Name.Equals(ScimAttributeNames.Primary, StringComparison.OrdinalIgnoreCase)
            && field is { Type: ScimAttributeType.Boolean, MultiValued: false });

    private static bool HasServerPrimary(
        ScimAttributeDefinition list
    ) => list.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
        && primary is
        {
            Mutability: ScimMutability.ReadOnly,
            Type: ScimAttributeType.Boolean,
            MultiValued: false,
        };

    private static void ValidateAssignedList(
        string schema,
        ScimAttributeDefinition list,
        JsonElement elements,
        ScimFilterEvaluator evaluator
    )
    {
        if (ScimMultiValueIdentity.HasServerAssignedKey(schema, list))
        {
            ScimMultiValueIdentity.Validate(schema, list, elements, evaluator);
        }

        if (!list.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
            || primary.Mutability != ScimMutability.ReadOnly
            || primary.Type != ScimAttributeType.Boolean
            || primary.MultiValued)
        {
            return;
        }

        var assigned = false;
        foreach (var element in elements.EnumerateArray())
        {
            if (!element.TryGetProperty(primary.Name, out var flag)
                || flag.ValueKind != JsonValueKind.True)
            {
                continue;
            }

            if (assigned)
            {
                throw ScimJsonInput.Invalid();
            }

            assigned = true;
        }
    }
}
