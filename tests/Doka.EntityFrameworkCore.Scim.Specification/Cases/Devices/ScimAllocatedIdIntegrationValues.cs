namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAllocatedIdIntegrationSpecification would exist once per server type; the
// cases share one instance of each value.
internal static class ScimAllocatedIdIntegrationValues
{
    internal static class IntegrationLab
    {
        internal static readonly ScimResourceTypeDefinition Type = ScimDeviceResourceTypes.EndpointApp;

        internal static readonly ScimResourceInput Input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { Type.BaseSchema.Id },
                    applicationName = "owner",
                    applicationType = "deviceControl",
                }),
            Type);

        internal static readonly Dictionary<bool, string> Suffixes = new()
        {
            [true] = "-opaque",
            [false] = "-uuid",
        };
    }
}
