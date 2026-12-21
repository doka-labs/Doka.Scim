namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimDeviceDeleteTransportSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimDeviceDeleteTransportValues
{
    internal static readonly string[] Modes = ["local", "shared", "backend"];

    internal static readonly string[] Bulk = ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"];

    internal static readonly ScimResourceTypeDefinition Sensor = new(
        "Sensor",
        "/Sensors",
        ScimDeviceResourceTypes.Device.BaseSchema,
        ScimDeviceResourceTypes.Device.Extensions);

    internal static class Authority
    {
        internal static readonly Uri Base = new("https://scim.example/scim");
    }
}
