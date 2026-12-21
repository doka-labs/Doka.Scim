namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimBleAddressDefault
{
    internal static bool Supply(
        ScimResourceTypeDefinition type,
        JsonObject body
    )
    {
        if (type.BaseSchema.Id != ScimDeviceSchemas.Device.Id
            || body[ScimDeviceCredentialStore.BluetoothSchema] is not JsonObject extension
            || extension[ScimAttributeNames.IsRandom] is not null)
        {
            return false;
        }

        extension[ScimAttributeNames.IsRandom] = false;

        return true;
    }
}
