using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The configurable rules of an account projection, observed at the account the application uses.</summary>
public abstract partial class ScimAccountRuleSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Alice = "alice";
    private const string Bob = "bob";
    private const string Carol = "carol";

    protected ScimAccountRuleSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Hr => new("tenant", "hr", "admin");
    private static ScimProvisioningScope Csv => new("partner", "csv", "admin");
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimAccountPolicy Policy(
        long generation = 1,
        string? leader = "hr",
        params ScimGroupRight[] rights
    ) => new("tenant", "app", generation, leader, rights) { LinkedTenants = ["partner"] };

    private static ScimGroupRight Right(
        ScimProvisioningScope scope,
        string group,
        string right,
        bool indirect = false
    ) => new(scope.SourceId, group, scope.SourceId + "-" + right, right, indirect, scope.TenantId);

    private static Task<ScimResourceSnapshot> ReplaceAsync(
        EfScimStore<AppDb> store,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        JsonObject document
    )
    {
        document["schemas"] = new JsonArray(type.BaseSchema.Id);

        return store.ReplaceAsync(
            scope,
            type,
            id,
            ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(document), type),
            null,
            TestCancellationToken);
    }

    private static Task<ScimResourceSnapshot> SetMembersAsync(
        EfScimStore<AppDb> store,
        ScimProvisioningScope scope,
        string group,
        string name,
        params string[] members
    ) => ReplaceAsync(
        store,
        scope,
        ScimIdentityResourceTypes.Group,
        group,
        new JsonObject
        {
            ["displayName"] = name,
            ["members"] = new JsonArray(
                members
                    .Select(JsonNode (member) => new JsonObject { ["value"] = member })
                    .ToArray()),
        });

    private static JsonObject User(
        string name,
        bool? active,
        string? displayName = null
    )
    {
        var document = new JsonObject { ["userName"] = name };
        if (active.HasValue)
        {
            document["active"] = active.Value;
        }

        if (displayName is not null)
        {
            document["displayName"] = displayName;
        }

        return document;
    }
}
