using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCircularBulkSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimCircularBulkValues
{
    internal const string WrongMemberType = "wrong-member-type";

    internal const string Second = "00000000-0000-4000-8000-000000000002";

    internal const string MovedEndpoint = "moved-endpoint";

    internal const string First = "00000000-0000-4000-8000-000000000001";

    internal static readonly ScimProvisioningScope Scope = new("tenant", "source", "actor");

    private static readonly ScimResourceTypeDefinition s_teamType = new(
        "ComponentTeam",
        "/Teams",
        ScimIdentityResourceTypes.Group.BaseSchema);

    private static readonly ScimResourceTypeDefinition s_moved = new(
        "ComponentTeam",
        "/MovedTeams",
        ScimIdentityResourceTypes.Group.BaseSchema);

    internal static readonly Dictionary<string, ScimBulkCreate[]> RejectedCycles = new(StringComparer.Ordinal)
    {
        [MovedEndpoint] = [TeamCreate(First, s_teamType), TeamCreate(Second, s_moved)],
        [WrongMemberType] = [Peer(First, Second, "Group"), Peer(Second, First, "User")],
    };

    internal static ScimBulkCreate Peer(
        string owner,
        string target,
        string targetType
    ) => new(
        owner,
        Scope,
        ScimIdentityResourceTypes.Group,
        ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimIdentityResourceTypes.Group.BaseSchema.Id },
                    displayName = owner,
                    members = new[]
                    {
                        new
                        {
                            value = target,
                            type = targetType,
                        },
                    },
                }),
            ScimIdentityResourceTypes.Group));

    private static ScimBulkCreate TeamCreate(
        string id,
        ScimResourceTypeDefinition type
    ) => new(
        id,
        Scope,
        type,
        ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimIdentityResourceTypes.Group.BaseSchema.Id },
                    displayName = "Office",
                }),
            type));
}
