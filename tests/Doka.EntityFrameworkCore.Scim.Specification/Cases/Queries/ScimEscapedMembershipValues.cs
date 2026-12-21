namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimEscapedMembershipSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimEscapedMembershipValues
{
    internal const string Members = "members";

    internal const string Groups = "groups";

    internal static class EscapedLab
    {
        internal static readonly Uri Root = new("https://scim.example/scim/v2/");

        internal static readonly ScimResourceTypeDefinition Staff = new(
            "User",
            "/v2/%53taff%3aPeople",
            ScimIdentitySchemas.User);

        internal static readonly ScimResourceTypeDefinition Teams = new(
            "Group",
            "/v2/%54eams%3aUnits",
            ScimIdentitySchemas.Group);

        internal static readonly ScimProvisioningScope Scope = new(
            "qualification",
            "escaped-memberships",
            "directory",
            serviceBase: Root,
            referenceTypes: [Staff, Teams]);

        internal static readonly Dictionary<string, ScimResourceTypeDefinition> Types = new(StringComparer.Ordinal)
        {
            [Members] = Teams,
            [Groups] = Staff,
        };

        internal static readonly Dictionary<string, (string Raw, string Letter)> Escapes = new(StringComparer.Ordinal)
        {
            [Members] = ("%53", "S"),
            [Groups] = ("%54", "T"),
        };
    }
}
