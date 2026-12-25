namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimLiveCursorSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimLiveCursorValues
{
    internal const string Remove = "remove";

    internal const string Add = "add";

    internal static readonly string[] PatchSchema = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    internal static readonly string[] InstanceNames = ["a1", "b2", "c3", "d4", "e5"];

    internal static class RetryLab
    {
        internal static readonly string[] UserSchema = [ScimIdentityResourceTypes.User.BaseSchema.Id];

        internal static readonly string[] GroupSchema = [ScimIdentityResourceTypes.Group.BaseSchema.Id];

        internal static readonly Dictionary<string, string[]> Earlier = new(StringComparer.Ordinal)
        {
            [Add] = [],
            [Remove] = [Add],
        };
    }
}
