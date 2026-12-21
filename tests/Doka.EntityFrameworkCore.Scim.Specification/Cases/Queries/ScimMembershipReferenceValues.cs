namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimMembershipReferenceSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimMembershipReferenceValues
{
    internal static Uri ServiceRoot { get; } = new("https://scim.example/scim/v2/");
}
