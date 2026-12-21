namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimStoreIntegrationSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimStoreIntegrationValues
{
    internal static readonly string[] MigrationProbe = ["Store_ScimIdentityReservations", "Users"];
}
