using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    private static readonly string[] s_memberPaths = ["members", "members.value", "members.type", "members.$ref"];

    [Theory]
    [InlineData("""{"value":"A"}""", null, """{"value":"A","type":"User","$ref":"Users/A"}""")]
    [InlineData("""{"value":"A","$ref":null}""", null, """{"value":"A","type":"User","$ref":"Users/A"}""")]
    [InlineData("""{"value":"A","type":"User"}""", null, """{"value":"A","type":"User","$ref":"Users/A"}""")]
    [InlineData("""{"value":"A"}""", "members.$ref", """{"value":"A","type":"User"}""")]
    [InlineData("""{"value":"A","$ref":null}""", "members.$ref", """{"value":"A","type":"User"}""")]
    [InlineData("""{"value":"A"}""", "members.type", """{"value":"A","$ref":"Users/A"}""")]
    public void Full_MemberTheProviderCompleted_CarriesTheValuesTheRecipientMaySee(
        string sent,
        string? hidden,
        string published
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var scope = new ScimProvisioningScope("tenant", "source", "actor").WithServiceBase(
            new Uri("https://example.test/scim/"));

        var state = MemberAddition(type, sent);
        var projection = new ScimResourceProjection(type, _ => true, (_, field) => field != hidden);

        // WHY: A feed bound to a channel receives only the changed paths the channel may read.
        var paths = s_memberPaths
            .Where(path => path != hidden)
            .ToArray();

        // Act
        var full = state.Full(
            Change(
                scope,
                type,
                "1",
                "PATCH",
                "transaction",
                2,
                paths),
            scope,
            projection,
            _ => true);

        // Assert
        var operation = Assert.Single(Assert.IsType<JsonArray>(Representable(full)["Operations"]));
        var member = Assert.Single(Assert.IsType<JsonArray>(operation?["value"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(published), member), member?.ToJsonString());
    }

    private static ScimPublicationState MemberAddition(
        ScimResourceTypeDefinition type,
        string sent
    )
    {
        var patch = ScimPatchParser.ParseElement(
            JsonElement.Parse(
                $$"""
                {"schemas":["{{ScimMessageUris.PatchOp}}"],
                "Operations":[{"op":"add","path":"members","value":[{{sent}}]}]}
                """),
            type);

        return new ScimPublicationState(
            new ScimResourceSnapshot(
                JsonElement.Parse($$"""{"schemas":["{{type.BaseSchema.Id}}"],"id":"1","displayName":"team"}"""),
                1),
            new ScimResourceSnapshot(
                JsonElement.Parse(
                    $$"""
                    {"schemas":["{{type.BaseSchema.Id}}"],"id":"1","displayName":"team",
                    "members":[{"value":"A","type":"User","$ref":"Users/A"}]}
                    """),
                2),
            patch,
            []);
    }
}
