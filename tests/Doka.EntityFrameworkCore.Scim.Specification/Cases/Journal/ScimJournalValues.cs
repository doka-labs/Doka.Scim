namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimJournalSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimJournalValues
{
    internal const string StaffSchema = "urn:example:staff";

    internal static readonly ScimResourceTypeDefinition StaffType = new(
        "User",
        "/Users",
        ScimIdentityResourceTypes.User.BaseSchema,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    StaffSchema,
                    "Staff",
                    [
                        new ScimAttributeDefinition("id", ScimAttributeType.Text),
                        new ScimAttributeDefinition("meta", ScimAttributeType.Text),
                        new ScimAttributeDefinition("schemas", ScimAttributeType.Text),
                    ]),
                false),
        ]);

    internal static ScimProvisioningScope AuditScope { get; } = new("tenant", "feed", "auditor");

    /// <summary>Gets the same source name and actor in another tenant.</summary>
    internal static ScimProvisioningScope OtherTenant { get; } = new("other-tenant", "feed", "auditor");

    internal static class RetentionRun
    {
        internal static ScimProvisioningScope Other { get; } = new("tenant", "other", "auditor");
    }
}
