using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on value paths over single complex values and on the field grants of their children.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const string BadgePath = BadgeSchema + ":badge";
    private const string PersonalName = """name[givenName eq "anna" and familyName eq "stern"]""";

    [Fact]
    public async Task PostSearch_ValuePathOverTheSensitiveName_FindsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeUsersAsync(cancellationToken);

        // Act
        var page = await host.ValuePathPageAsync(true, PersonalName, "all", cancellationToken);

        // Assert
        Assert.Equal(1, (int?)page["totalResults"]);
        Assert.Equal(["complete"], UserNames(page));
    }

    [Fact]
    public async Task List_ValuePathOverTheSensitiveNameInTheUri_IsForbiddenAsSensitive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeUsersAsync(cancellationToken);

        // Act
        using var protectedUri = await host.SendValuePathAsync(false, PersonalName, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, protectedUri.StatusCode);
        Assert.Equal("sensitive", (string?)(await BodyAsync(protectedUri, cancellationToken))["scimType"]);
    }

    [Theory]
    [InlineData(false, "name[givenName pr and familyName pr]", "complete,other")]
    [InlineData(true, "name[givenName pr and familyName pr]", "complete,other")]
    [InlineData(false, "name[not (familyName pr)]", "partial")]
    [InlineData(true, "name[not (familyName pr)]", "partial")]
    [InlineData(false, "not (name[givenName pr])", "absent")]
    [InlineData(true, "not (name[givenName pr])", "absent")]
    [InlineData(false, BadgePath + "[label eq \"gold\" and code eq \"A\"]", "complete")]
    [InlineData(true, BadgePath + "[label eq \"gold\" and code eq \"A\"]", "complete")]
    [InlineData(false, BadgePath + "[not (code pr)]", "partial")]
    [InlineData(true, BadgePath + "[not (code pr)]", "partial")]
    public async Task Search_ValuePathOverASingleComplexValue_CorrelatesTheChildrenOfThatValue(
        bool post,
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeUsersAsync(cancellationToken);
        var names = expected.Split(',');

        // Act
        var page = await host.ValuePathPageAsync(post, filter, "all", cancellationToken);

        // Assert
        Assert.Equal(names.Length, (int?)page["totalResults"]);
        Assert.Equal(names, UserNames(page));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_ValuePathOverReadableChildrenOfAPartlyDeniedValue_MatchesAndOmitsTheDeniedChild(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeUsersAsync(cancellationToken);

        // Act
        var page = await host.ValuePathPageAsync(
            post,
            BadgePath + "[label eq \"gold\"]",
            "nested-child-denied",
            cancellationToken);

        // Assert
        Assert.Equal(2, (int?)page["totalResults"]);
        Assert.Equal(["complete", "partial"], UserNames(page));
        Assert.All(
            page["Resources"]
                ?.AsArray()
            ?? [],
            row => Assert.Null(row?[BadgeSchema]?["badge"]?["code"]));
    }

    [Theory]
    [InlineData(false, "nested-child-denied")]
    [InlineData(true, "nested-child-denied")]
    [InlineData(false, "nested-parent-denied")]
    [InlineData(true, "nested-parent-denied")]
    [InlineData(false, "nested-schema-denied")]
    [InlineData(true, "nested-schema-denied")]
    public async Task Search_ValuePathOverAChildParentOrSchemaTheCallerCannotRead_IsForbidden(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeUsersAsync(cancellationToken);

        // Act
        using var denied = await host.SendValuePathAsync(post, BadgePath + "[code eq \"A\"]", actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    /// <summary>
    /// Starts a host with a single complex badge of label and code and creates complete, partial, other and absent
    /// with the matching names and badges.
    /// </summary>
    private static async Task<ScimSearchHttpTests> StartBadgeUsersAsync(
        CancellationToken cancellationToken
    )
    {
        var user = ScimIdentityResourceTypes.User;
        var extension = new ScimSchemaDefinition(
            BadgeSchema,
            "Badges",
            [
                new ScimAttributeDefinition(
                    "badge",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("code", ScimAttributeType.Text),
                    ]),
            ]);

        var type = new ScimResourceTypeDefinition(
            user.Name,
            user.Endpoint,
            user.BaseSchema,
            [new ScimSchemaExtension(extension, false)]);

        var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);
        await host.CreateBadgeUserAsync("complete", "Anna", "Stern", "gold", "A", cancellationToken);
        await host.CreateBadgeUserAsync("partial", "Anna", null, "gold", null, cancellationToken);
        await host.CreateBadgeUserAsync("other", "Franz", "Stern", "silver", "A", cancellationToken);
        await host.CreateBadgeUserAsync("absent", null, null, null, null, cancellationToken);

        return host;
    }

    private async Task CreateBadgeUserAsync(
        string login,
        string? given,
        string? family,
        string? label,
        string? code,
        CancellationToken cancellationToken
    )
    {
        var schemas = new JsonArray(ScimIdentityResourceTypes.User.BaseSchema.Id);
        var body = new JsonObject
        {
            ["schemas"] = schemas,
            ["userName"] = login,
        };

        if (given is not null)
        {
            var name = new JsonObject { ["givenName"] = given };
            if (family is not null)
            {
                name["familyName"] = family;
            }

            body["name"] = name;
        }

        if (label is not null)
        {
            schemas.Add(BadgeSchema);
            var value = new JsonObject { ["label"] = label };
            if (code is not null)
            {
                value["code"] = code;
            }

            body[BadgeSchema] = new JsonObject { ["badge"] = value };
        }

        using var created = await SendAsync("Users", "all", body, cancellationToken);
        created.EnsureSuccessStatusCode();
    }

    private Task<HttpResponseMessage> SendValuePathAsync(
        bool post,
        string filter,
        string actor,
        CancellationToken cancellationToken
    ) => post
        ? SendAsync(
            "Users/.search",
            actor,
            new JsonObject
            {
                ["schemas"] = new JsonArray(SearchSchema),
                ["filter"] = filter,
                ["sortBy"] = "userName",
                ["startIndex"] = 1,
            },
            cancellationToken)
        : SendAsync(
            "Users?startIndex=1&sortBy=userName&filter=" + Uri.EscapeDataString(filter),
            actor,
            cancellationToken);

    private async Task<JsonObject> ValuePathPageAsync(
        bool post,
        string filter,
        string actor,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendValuePathAsync(post, filter, actor, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }
}
