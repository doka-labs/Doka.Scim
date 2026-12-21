namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimSharedSearchRateSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimSharedSearchRateValues
{
    internal static class Access
    {
        internal static readonly Uri Base = new("https://scim.example/scim");
    }

    internal static class Authentication
    {
        internal static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
        {
            ["Bearer candidate-fixture"] = "candidate-client",
            ["Bearer fixture"] = "client",
        };
    }
}
