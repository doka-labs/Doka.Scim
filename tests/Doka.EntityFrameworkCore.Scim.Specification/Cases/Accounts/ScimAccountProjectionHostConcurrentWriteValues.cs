namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAccountProjectionHostConcurrentWriteSpecification would exist once per server
// type; the cases share one instance of each value.
internal static class ScimAccountProjectionHostConcurrentWriteValues
{
    internal static readonly string[] PatchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];
}
