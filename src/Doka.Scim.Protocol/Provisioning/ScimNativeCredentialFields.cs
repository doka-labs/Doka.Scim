namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimNativeCredentialFields
{
    internal static bool IsNative(
        ScimResourceTypeDefinition type,
        string schemaId,
        string attribute
    )
    {
        ScimSchemaDefinition? schema = null;
        if (type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id
            && schemaId == type.BaseSchema.Id)
        {
            schema = ScimDeviceSchemas.EndpointApp;
        }
        else if (ScimDeviceSchemas.TryGetPairingSchema(type, schemaId, out _, out var pairing))
        {
            schema = pairing;
        }

        return schema is not null && schema.TryGetAttribute(attribute, out var field) && Returnable(field);
    }

    internal static IEnumerable<(string SchemaId, string Attribute)> Present(
        ScimResourceTypeDefinition type,
        JsonObject document
    )
    {
        if (type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
        {
            foreach (var field in ScimDeviceSchemas.EndpointApp.Attributes)
            {
                if (Returnable(field)
                    && document[field.Name] is not null)
                {
                    yield return (type.BaseSchema.Id, field.Name);
                }
            }
        }
        else if (type.BaseSchema.Id == ScimDeviceSchemas.Device.Id)
        {
            foreach (var method in ScimDeviceSchemas.BlePairingMethods)
            {
                if (!ScimDeviceSchemas.TryGetPairingSchema(type, method.Id, out var parent, out _)
                    || document[parent.Id] is not JsonObject ble
                    || ble[method.Id] is not JsonObject values)
                {
                    continue;
                }

                foreach (var field in method.Attributes)
                {
                    if (Returnable(field)
                        && values[field.Name] is not null)
                    {
                        yield return (method.Id, field.Name);
                    }
                }
            }
        }
    }

    private static bool Returnable(
        ScimAttributeDefinition field
    ) => field.RequiresProtectedStorage
        && field.Mutability != ScimMutability.WriteOnly
        && field.Returned != ScimReturned.Never;
}
