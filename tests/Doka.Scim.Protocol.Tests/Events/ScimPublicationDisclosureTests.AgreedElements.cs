using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    private const string Channels = "urn:example:scim:schemas:extension:channels:1.0:User";

    private static readonly ScimResourceTypeDefinition s_channelled = new(
        "Channelled",
        "/Channelled",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Channels,
                    "Channels",
                    [
                        new ScimAttributeDefinition(
                            "channels",
                            ScimAttributeType.Complex,
                            true,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("value", ScimAttributeType.Text),
                                new ScimAttributeDefinition("type", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "secret",
                                    ScimAttributeType.Text,
                                    returned: ScimReturned.Never),
                            ]),
                    ]),
                false),
        ]);

    [Fact]
    public void Full_AgreedReplaceThatCreatedTheElement_PublishesTheAddOfTheElement()
    {
        // Arrange
        var state = AgreedChange(
            ScimIdentityResourceTypes.User,
            """{"emails":[{"type":"work","value":"ada@work.example"}]}""",
            """
            {"emails":[{"type":"work","value":"ada@work.example"},{"type":"external","value":"ada@partner.example"}]}
            """,
            """
            {"op":"replace","path":"emails[type eq \"external\"].value","value":"ada@partner.example"}
            """);

        // Act
        var operations = AgreedOperations(state, ScimIdentityResourceTypes.User, "emails");

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse(
                    """
                    [{"op":"add","path":"emails","value":[{"type":"external","value":"ada@partner.example"}]}]
                    """),
                operations));
    }

    [Fact]
    public void Full_AgreedRemoveThatRemovedTheElement_PublishesTheRemoveOfTheElement()
    {
        // Arrange
        var state = AgreedChange(
            ScimIdentityResourceTypes.User,
            """
            {"emails":[{"type":"work","value":"ada@work.example"},{"type":"external","value":"ada@partner.example"}]}
            """,
            """{"emails":[{"type":"work","value":"ada@work.example"}]}""",
            """{"op":"remove","path":"emails[type eq \"external\"].value"}""");

        // Act
        var operations = AgreedOperations(state, ScimIdentityResourceTypes.User, "emails");

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse("""[{"op":"remove","path":"emails[type eq \"external\"]"}]"""),
                operations));
    }

    [Fact]
    public void Full_AgreedReplaceOfAnExistingElement_KeepsTheReplaceOfTheSubAttribute()
    {
        // Arrange
        var state = AgreedChange(
            ScimIdentityResourceTypes.User,
            """{"emails":[{"type":"external","value":"ada@old.example","display":"Partner"}]}""",
            """{"emails":[{"type":"external","value":"ada@partner.example","display":"Partner"}]}""",
            """
            {"op":"replace","path":"emails[type eq \"external\"].value","value":"ada@partner.example"}
            """);

        // Act
        var operations = AgreedOperations(state, ScimIdentityResourceTypes.User, "emails");

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse(
                    """
                    [{"op":"replace","path":"emails[type eq \"external\"].value","value":"ada@partner.example"}]
                    """),
                operations));
    }

    [Fact]
    public void Full_AgreedReplaceThatCreatedAnExtensionElement_PublishesTheAddUnderTheSchema()
    {
        // Arrange
        var state = AgreedChange(
            s_channelled,
            string.Empty,
            $$"""{"{{Channels}}":{"channels":[{"type":"external","value":"ada-chat"}] } }""",
            $$"""{"op":"replace","path":"{{Channels}}:channels[type eq \"external\"].value","value":"ada-chat"}""");

        // Act
        var operations = AgreedOperations(state, s_channelled, Channels + ":channels");

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse(
                    $$"""
                    [{"op":"add","path":"{{Channels}}:channels","value":[{"type":"external","value":"ada-chat"}]}]
                    """),
                operations));
    }

    [Fact]
    public void Full_AgreedElementCreatedWithASubAttributeNeverReturned_PublishesTheElementWithoutIt()
    {
        // Arrange
        var state = AgreedChange(
            s_channelled,
            string.Empty,
            $$"""{"{{Channels}}":{"channels":[{"type":"external","secret":"s3"}] } }""",
            $$"""{"op":"replace","path":"{{Channels}}:channels[type eq \"external\"].secret","value":"s3"}""");

        // Act
        var operations = AgreedOperations(state, s_channelled, Channels + ":channels");

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse($$"""[{"op":"add","path":"{{Channels}}:channels","value":[{"type":"external"}]}]"""),
                operations));
    }

    [Fact]
    public void Full_AgreedElementCreatedAgainAfterTheListWasRemoved_PublishesBothAdds()
    {
        // Arrange
        const string mark = "\"" + ScimPatchParser.AgreedElementMember + "\":true";
        var patch = ScimPatchParser.ParseRewritten(
            Encoding.UTF8.GetBytes(
                $$"""
                {"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[
                {"op":"replace","path":"emails[type eq \"external\"].value","value":"a@x.example",{{mark}} },
                {"op":"remove","path":"emails"},
                {"op":"replace","path":"emails[type eq \"external\"].value","value":"b@x.example",{{mark}} }]}
                """),
            ScimIdentityResourceTypes.User,
            ScimCompatibilityProfile.Default,
            10,
            null,
            64,
            true);

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(AgreedUser(ScimIdentityResourceTypes.User, string.Empty), 1),
            new ScimResourceSnapshot(
                AgreedUser(
                    ScimIdentityResourceTypes.User,
                    """{"emails":[{"type":"external","value":"b@x.example"}]}"""),
                2),
            patch,
            []);

        // Act
        var operations = AgreedOperations(state, ScimIdentityResourceTypes.User, "emails");

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse(
                    """
                    [{"op":"add","path":"emails","value":[{"type":"external","value":"a@x.example"}]},
                    {"op":"remove","path":"emails"},
                    {"op":"add","path":"emails","value":[{"type":"external","value":"b@x.example"}]}]
                    """),
                operations));
    }

    private static ScimPublicationState AgreedChange(
        ScimResourceTypeDefinition type,
        string before,
        string after,
        string operation
    )
    {
        var patch = ScimPatchParser.ParseRewritten(
            Encoding.UTF8.GetBytes(
                $$"""
                {"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[
                {{operation.Trim()[..^1]}},"{{ScimPatchParser.AgreedElementMember}}":true}]}
                """),
            type,
            ScimCompatibilityProfile.Default,
            10,
            null,
            64,
            true);

        return new ScimPublicationState(
            new ScimResourceSnapshot(AgreedUser(type, before), 1),
            new ScimResourceSnapshot(AgreedUser(type, after), 2),
            patch,
            []);
    }

    private static JsonElement AgreedUser(
        ScimResourceTypeDefinition type,
        string members
    )
    {
        var user = new JsonObject
        {
            ["schemas"] = new JsonArray(
                type
                    .Extensions
                    .Select(extension => (JsonNode?)extension.Schema.Id)
                    .Prepend(type.BaseSchema.Id)
                    .ToArray()),
            ["id"] = "1",
            ["userName"] = "ada",
        };

        if (members.Length > 0)
        {
            foreach (var (name, value) in Assert
                .IsType<JsonNode>(JsonNode.Parse(members), exactMatch: false)
                .AsObject()
                .ToArray())
            {
                user[name] = value?.DeepClone();
            }
        }

        return JsonSerializer.SerializeToElement(user);
    }

    private static JsonNode? AgreedOperations(
        ScimPublicationState state,
        ScimResourceTypeDefinition type,
        string changedPath
    )
    {
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var full = Representable(
            state.Full(
                Change(
                    scope,
                    type,
                    "1",
                    "PATCH",
                    "operation",
                    2,
                    changedPath),
                scope,
                OpenProjection(type),
                _ => true));

        return full["Operations"];
    }
}
