namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic specification would exist once per server type.
internal static class ScimStoreReadRetryValues
{
    internal const string SubjectKey = "subject";

    internal static readonly ScimProvisioningScope Scope = new(
        "tenant",
        "source",
        "client",
        serviceBase: new Uri("https://scim.example/scim"));
}
