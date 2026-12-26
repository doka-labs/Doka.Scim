using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAsyncRetentionSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimAsyncRetentionValues
{
    internal static readonly ScimProvisioningScope Scope = new("tenant", "source", "actor");

    internal static readonly ScimAsyncIntent Missing = new(
        "6c0e1c7e4b2a4f0f9a3b5d7e8f901234",
        Scope,
        "User",
        "PATCH",
        "subject",
        [1],
        [2]) { CollectionKey = ScimAsyncIntent.CollectionKeyFor(ScimIdentityResourceTypes.User) };

    internal static readonly ScimAsyncOptions Lifetimes = new()
    {
        ResultLifetime = TimeSpan.FromDays(7),
        HistoryLifetime = TimeSpan.FromDays(90),
    };

    internal static class ManagerLab
    {
        internal static readonly string Enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

        internal static readonly ScimResourceTypeDefinition Type = ScimIdentityResourceTypes.User;

        internal static readonly string[] PatchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

        internal static readonly ScimProvisioningScope ManagerScope = new(
            "tenant",
            "async-manager",
            "reader",
            serviceBase: new Uri("https://scim.example/scim/v2/"),
            referenceTypes: [ScimIdentityResourceTypes.User]);
    }
}
