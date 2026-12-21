namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("null", true)]
    [InlineData("null", false)]
    [InlineData("[]", true)]
    [InlineData("[]", false)]
    public async Task Patch_EmptyAdditionToMembers_PreservesBothResourcesAndTheirJournals(
        string literal,
        bool namedPath
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (user, team) = await CreateUserInGroupAsync(cancellationToken);
        var originalGroup = await ReadResourceAsync("Groups/" + team, cancellationToken);
        var originalUser = await ReadResourceAsync("Users/" + user, cancellationToken);
        var groupHistory = await ReadChangedAttributesAsync(team, cancellationToken);
        var userHistory = await ReadChangedAttributesAsync(user, cancellationToken);
        var value = JsonNode.Parse(literal);
        var operation = namedPath
            ? new JsonObject
            {
                ["op"] = "add",
                ["path"] = "members",
                ["value"] = value,
            }
            : new JsonObject
            {
                ["op"] = "add",
                ["value"] = new JsonObject { ["members"] = value },
            };

        // Act
        using var patched = await SendAsync(
            "Groups/" + team,
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                ["Operations"] = new JsonArray(operation),
            },
            HttpMethod.Patch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(
            team,
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(originalUser["groups"], exactMatch: false)[0],
                    exactMatch: false)["value"]);

        Assert.True(JsonNode.DeepEquals(originalGroup, await ReadResourceAsync("Groups/" + team, cancellationToken)));
        Assert.True(JsonNode.DeepEquals(originalUser, await ReadResourceAsync("Users/" + user, cancellationToken)));
        Assert.Equal(groupHistory, await ReadChangedAttributesAsync(team, cancellationToken));
        Assert.Equal(userHistory, await ReadChangedAttributesAsync(user, cancellationToken));
    }

    private async Task<(string User, string Team)> CreateUserInGroupAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            "Users",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = "subject",
            },
            cancellationToken);

        RequireStatus(created, HttpStatusCode.Created);
        var user = Assert
            .IsType<JsonNode>((await BodyAsync(created, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();

        using var group = await SendAsync(
            "Groups",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = "team",
                ["members"] = new JsonArray(
                    new JsonObject
                    {
                        ["value"] = user,
                        ["type"] = "User",
                    }),
            },
            cancellationToken);

        RequireStatus(group, HttpStatusCode.Created);

        return (user, Assert
            .IsType<JsonNode>((await BodyAsync(group, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>());
    }

    private async Task<JsonObject> ReadResourceAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var fetched = await SendAsync(path, "all", cancellationToken);
        RequireStatus(fetched, HttpStatusCode.OK);

        return await BodyAsync(fetched, cancellationToken);
    }
}
