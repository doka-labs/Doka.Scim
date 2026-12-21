using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on filtering and sorting by extension values the caller may or may not read.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private static string ReusedUserNameField => BadgeSchema + ":userName";

    [Fact]
    public async Task List_FilterOnAReusedUserNameDescriptorInAnExtension_ComparesInTheNamespaceOfTheExtension()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartReusedUserNameHostAsync(cancellationToken);

        // Act
        var page = await host.PageAsync(
            "Users?filter=" + Uri.EscapeDataString(ReusedUserNameField + " eq \"STRASSE\""),
            "all",
            cancellationToken);

        // Assert
        Assert.Equal(
            "alpha",
            (string?)Assert
                .Single(
                    page["Resources"]
                        ?.AsArray()
                    ?? [])?["userName"]);
    }

    [Fact]
    public async Task List_SortByAReusedUserNameDescriptorInAnExtension_OrdersByTheValuesOfTheExtension()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartReusedUserNameHostAsync(cancellationToken);

        // Act
        var page = await host.PageAsync(
            "Users?sortBy=" + Uri.EscapeDataString(ReusedUserNameField),
            "all",
            cancellationToken);

        // Assert
        Assert.Equal(["beta", "alpha"], UserNames(page));
    }

    [Theory]
    [InlineData(" pr", "filter")]
    [InlineData("", "sortBy")]
    public async Task List_FilterOrSortOnAnExtensionTheCallerCannotRead_IsForbidden(
        string suffix,
        string parameter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartReusedUserNameHostAsync(cancellationToken);
        var query = parameter + "=" + Uri.EscapeDataString(ReusedUserNameField + suffix);

        // Act
        var reply = await host.ReplyAsync("Users?" + query, "nested-schema-denied", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Theory]
    [InlineData("all", 2, "beta")]
    [InlineData("nested-child-denied", 1, "alpha")]
    public async Task List_SortByAMultiValuedChild_UsesTheFirstOccurrenceTheCallerCanRead(
        string actor,
        int alphaBadges,
        string first
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartMultiValueBadgeHostAsync(cancellationToken);

        // Act
        var page = await host.PageAsync(
            "Users?sortBy=" + Uri.EscapeDataString(BadgeSchema + ":badge.label"),
            actor,
            cancellationToken);

        // Assert
        var items = page["Resources"]
                ?.AsArray()
            ?? [];

        var alpha = Assert.Single(items, item => (string?)item?["userName"] == "alpha");
        Assert.Equal(
            alphaBadges,
            alpha?[BadgeSchema]?["badge"]
                ?.AsArray()
                .Count);

        Assert.Equal(first, (string?)items[0]?["userName"]);
    }

    /// <summary>
    /// Starts a host whose user type reuses the user name descriptor in the badge extension and creates alpha with
    /// the badge Strasse and beta with the badge alpha.
    /// </summary>
    private static async Task<ScimSearchHttpTests> StartReusedUserNameHostAsync(
        CancellationToken cancellationToken
    )
    {
        if (!ScimIdentitySchemas.User.TryGetAttribute("userName", out var userName))
        {
            throw new InvalidOperationException("The user schema has no user name.");
        }

        var type = new ScimResourceTypeDefinition(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [new ScimSchemaExtension(new ScimSchemaDefinition(BadgeSchema, "Badge", [userName]), false)]);

        var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);
        foreach (var (name, badge) in new[] { ("alpha", "Stra\u00dfe"), ("beta", "alpha") })
        {
            using var created = await host.SendAsync(
                "Users",
                "all",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(type.BaseSchema.Id, BadgeSchema),
                    ["userName"] = name,
                    [BadgeSchema] = new JsonObject { ["userName"] = badge },
                },
                cancellationToken);

            created.EnsureSuccessStatusCode();
        }

        return host;
    }

    /// <summary>
    /// Starts a host with a multi-valued badge of label and code and creates alpha, whose first badge holds only a
    /// code, and beta with a single labelled badge.
    /// </summary>
    private static async Task<ScimSearchHttpTests> StartMultiValueBadgeHostAsync(
        CancellationToken cancellationToken
    )
    {
        var user = ScimIdentityResourceTypes.User;
        var extension = new ScimSchemaDefinition(
            BadgeSchema,
            "Badge",
            [
                new ScimAttributeDefinition(
                    "badge",
                    ScimAttributeType.Complex,
                    multiValued: true,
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
        foreach (var name in new[] { "alpha", "beta" })
        {
            var values = new JsonArray();
            if (name == "alpha")
            {
                values.Add(new JsonObject { ["code"] = "private" });
            }

            values.Add(new JsonObject { ["label"] = name });
            using var created = await host.SendAsync(
                "Users",
                "all",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(user.BaseSchema.Id, BadgeSchema),
                    ["userName"] = name,
                    [BadgeSchema] = new JsonObject { ["badge"] = values },
                },
                cancellationToken);

            created.EnsureSuccessStatusCode();
        }

        return host;
    }
}
