namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCompletionCredentialSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimCompletionCredentialValues
{
    internal static class Authority
    {
        internal static Uri Base { get; } = new("https://scim.example/scim/");
    }
}
