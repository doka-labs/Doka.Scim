namespace Doka.Scim;

/// <summary>Provisionable device and endpoint application types.</summary>
[PublicAPI]
public static class ScimDeviceResourceTypes
{
    /// <summary>Gets the device resource type with its network access extensions.</summary>
    public static ScimResourceTypeDefinition Device { get; } = new(
        ScimResourceTypeNames.Device,
        "/Devices",
        ScimDeviceSchemas.Device,
        ScimDeviceSchemas.DeviceExtensions.Select(schema => new ScimSchemaExtension(schema, false)))
    {
        Description = "A provisioned device.",
    };

    /// <summary>Gets the endpoint application resource type.</summary>
    public static ScimResourceTypeDefinition EndpointApp { get; } =
        new(ScimResourceTypeNames.EndpointApp, "/EndpointApps", ScimDeviceSchemas.EndpointApp)
        {
            Description = "An endpoint application for device services.",
        };
}
