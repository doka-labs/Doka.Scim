namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimResourceOperationSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimResourceOperationValues
{
    internal static readonly Uri ServiceBase = new("https://scim.example/scim");
    internal static readonly ScimProvisioningScope Scope = new("operation", "source", "client");
    internal static readonly string[] RespondAsync = ["respond-async"];
    internal static readonly string[] WaitOneSecond = ["respond-async", "wait=1"];
}
