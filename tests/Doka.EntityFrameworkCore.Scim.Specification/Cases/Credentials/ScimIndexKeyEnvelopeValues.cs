using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimIndexKeyEnvelopeSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimIndexKeyEnvelopeValues
{
    internal static class KeyCustody
    {
        internal static ScimIndexKeyBinding Binding { get; } = new(
            "installation",
            "tenant",
            "source",
            "users",
            "v1",
            "state",
            "key");
    }
}
