using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

/// <summary>The Full event of a PUT: the replacement as the recipient can repeat it.</summary>
public sealed partial class ScimPublicationDisclosureTests
{
    // WHY: The stored resource carries no unassigned attribute, whichever way the client left it out. The event names
    // the removal the same way. https://www.rfc-editor.org/rfc/rfc7643#section-2.5
    [Theory]
    [InlineData("title", ""","emails":[{"value":"ann@example.org","type":"work"}]""")]
    [InlineData("emails", ""","title":"Engineer" """)]
    public void Full_ReplacementThatUnassignsAnAttribute_OmitsTheAttribute(
        string unassigned,
        string remaining
    )
    {
        // Arrange
        var state = Replacement(
            ""","title":"Engineer","emails":[{"value":"ann@example.org","type":"work"}]""",
            remaining);

        // Act
        var full = ReplacementEvent(state, _ => true, unassigned);

        // Assert
        Assert.NotNull(full);
        Assert.False(full.ContainsKey(unassigned));
        Assert.Equal("person", (string?)full["userName"]);
    }

    // WHY: A client may send a readOnly value, and the server ignores it. The event must not present the value of the
    // server as a part of the replacement.
    [Fact]
    public void Full_ReplacementOfAUserWithReadOnlyValues_OmitsThem()
    {
        // Arrange
        const string groups = ""","groups":[{"value":"team"}]""";
        var state = Replacement(""","title":"Engineer" """ + groups, ""","title":"Manager" """ + groups);

        // Act
        var full = ReplacementEvent(state, _ => true, "title");

        // Assert
        Assert.NotNull(full);
        Assert.Equal("Manager", (string?)full["title"]);
        Assert.False(full.ContainsKey("groups"));
        Assert.False(full.ContainsKey("id"));
    }

    [Fact]
    public void Full_ReplacementThatKeepsAWithheldField_OmitsTheField()
    {
        // Arrange
        var state = Replacement(
            ""","title":"Engineer","nickName":"Ann" """,
            ""","title":"Manager","nickName":"Ann" """);

        // Act
        var full = ReplacementEvent(state, field => field != "nickName", "title");

        // Assert
        Assert.NotNull(full);
        Assert.Equal("Manager", (string?)full["title"]);
        Assert.False(full.ContainsKey("nickName"));
    }

    [Fact]
    public void Full_ReplacementThatChangesAWithheldField_ReturnsNull()
    {
        // Arrange
        var state = Replacement(
            ""","title":"Engineer","nickName":"Ann" """,
            ""","title":"Manager","nickName":"Annie" """);

        // Act
        var full = ReplacementEvent(state, field => field != "nickName", "title", "nickName");

        // Assert
        Assert.Null(full);
    }

    // WHY: RFC 7644 lets a PATCH succeed that changes nothing. The recipient gets the operation as the client sent it.
    // https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2
    [Fact]
    public void Full_PatchThatChangesNothing_KeepsItsOperation()
    {
        // Arrange
        var body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"replace","path":"title","value":"Engineer"}]}
            """u8.ToArray();

        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope("tenant", "source", "writer");
        var unchanged = UserWith(""","title":"Engineer" """);
        var state = new ScimPublicationState(
            new ScimResourceSnapshot(unchanged, 1),
            new ScimResourceSnapshot(unchanged, 1),
            ScimPatchParser.Parse(body, type),
            []);

        // Act
        var full = state.Full(
            Change(scope, type, "subject", "PATCH", "txn", 1),
            scope,
            OpenProjection(type),
            _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.True(
            JsonElement.DeepEquals(
                JsonSerializer.Deserialize<JsonElement>(body),
                JsonSerializer.SerializeToElement(full)));
    }

    private static JsonObject? ReplacementEvent(
        ScimPublicationState state,
        Func<string, bool> allowsField,
        params string[] changedPaths
    )
    {
        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope("tenant", "source", "writer");

        return state.Full(
            Change(
                scope,
                type,
                "subject",
                "PUT",
                "txn",
                2,
                changedPaths),
            scope,
            new ScimResourceProjection(type, _ => true, (_, field) => allowsField(field)),
            _ => true);
    }

    private static ScimPublicationState Replacement(
        string before,
        string after
    ) => new(new ScimResourceSnapshot(UserWith(before), 1), new ScimResourceSnapshot(UserWith(after), 2), [], []);

    private static JsonElement UserWith(
        string members
    ) => JsonSerializer.Deserialize<JsonElement>(
        $$"""
        {"schemas":["{{ScimIdentityResourceTypes.User.BaseSchema.Id}}"],"id":"subject","userName":"person"{{members}}}
        """);
}
