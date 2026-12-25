namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimIdAllocationSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimIdAllocationValues
{
    internal const string Extension = ScimSchemaUris.EndpointApplications;
    internal const string CollidingId = "7df55332-b5e2-4c98-b01b-1e76d85e1cfc";

    internal static readonly ScimResourceTypeDefinition App = ScimDeviceResourceTypes.EndpointApp;

    internal static readonly ScimResourceTypeDefinition Device = ScimDeviceResourceTypes.Device;

    internal static readonly ScimProvisioningScope Native = AllocationScope("native-uuid");

    internal static readonly ScimProvisioningScope Opaque = AllocationScope("opaque");

    internal static readonly ScimResourceInput AppInput = ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { App.BaseSchema.Id },
                applicationName = "owner",
                applicationType = "deviceControl",
            }),
        App);

    private static readonly ScimResourceInput s_userInput = ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                userName = "competing",
            }),
        ScimIdentityResourceTypes.User);

    internal static readonly Dictionary<string, (ScimResourceTypeDefinition Type, ScimResourceInput Input)>
        Competitors = new(StringComparer.Ordinal)
        {
            ["collision"] = (App, AppInput),
            ["cross-type"] = (ScimIdentityResourceTypes.User, s_userInput),
        };

    private static ScimProvisioningScope AllocationScope(
        string source
    ) => new("allocation", source, "owner", serviceBase: new Uri("https://example.test/scim/"));
}
