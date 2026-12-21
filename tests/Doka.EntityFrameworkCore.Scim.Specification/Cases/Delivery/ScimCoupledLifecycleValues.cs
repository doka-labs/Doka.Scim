using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCoupledLifecycleSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimCoupledLifecycleValues
{
    internal static class LifecycleLab
    {
        internal static readonly ScimProvisioningScope Scope = new("lifecycle", "coupled", "publisher");

        internal static readonly ScimSetFeed Feed = new(Scope, "accounts", "one", "issuer", "audience", "receiver");

        internal static readonly ScimResourceTypeDefinition User = ScimIdentityResourceTypes.User;
    }
}
