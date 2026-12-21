namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimProtectedReferences
{
    internal static void Validate(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimAttributeDefinition field,
        JsonElement value
    )
    {
        if (value.ValueKind == JsonValueKind.Null
            || field.Type is not (ScimAttributeType.Complex or ScimAttributeType.Reference))
        {
            return;
        }

        var pending = new Stack<(ScimAttributeDefinition Field, JsonElement Value)>();
        pending.Push((field, value));
        ScimReferenceComparison? references = null;
        while (pending.TryPop(out var item))
        {
            if (item.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in item.Value.EnumerateArray())
                {
                    pending.Push((item.Field, child));
                }
            }
            else if (item.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var child in item.Value.EnumerateObject())
                {
                    if (item.Field.TryGetSubAttribute(child.Name, out var descriptor))
                    {
                        pending.Push((descriptor, child.Value));
                    }
                }
            }
            else if (item.Field.Type == ScimAttributeType.Reference
                && item.Value.ValueKind == JsonValueKind.String)
            {
                references ??= ScimTypedScalarPredicate.References(
                    scope.ServiceBase,
                    type,
                    scope.EffectiveReferenceTypes);

                _ = references.GetAssignedKey(item.Value.GetRequiredString(), item.Field);
            }
        }
    }
}
