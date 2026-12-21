namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Put_TwoImmutableChildrenWithTheSameType_KeepsBothAndJournalsOnlyAVersionChange(
        bool user,
        bool reorder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeHostAsync(user, cancellationToken);
        var (item, initialVersion) = await host.CreateBadgeResourceAsync(user, cancellationToken);
        var initialCount = await host.CountRevisionsAsync(item, cancellationToken);

        // Act
        using var accepted = await host.SendAsync(
            item,
            "all",
            BadgeDocument(user, reorder, "issuer-a"),
            HttpMethod.Put,
            cancellationToken);

        // Assert
        Assert.Equal(1, initialCount);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var persisted = await host.ReadResourceAsync(item, cancellationToken);
        var badges = Assert
            .IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(persisted[BadgeSchema], exactMatch: false)["badges"],
                exactMatch: false)
            .AsArray();

        Assert.Equal(2, badges.Count);
        Assert.All(
            badges,
            badge => Assert.Equal(
                "work",
                (string?)Assert
                    .IsType<JsonNode>(badge, exactMatch: false)["type"]));

        Assert.Single(
            badges,
            badge => (string?)Assert
                    .IsType<JsonNode>(badge, exactMatch: false)["serial"]
                == "A");

        Assert.Single(
            badges,
            badge => (string?)Assert
                    .IsType<JsonNode>(badge, exactMatch: false)["serial"]
                == "B");

        var committedVersion = Assert
            .IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(persisted["meta"], exactMatch: false)["version"],
                exactMatch: false)
            .GetValue<string>();

        var added = await host.CountRevisionsAsync(item, cancellationToken) - initialCount;
        Assert.InRange(added, 0, 1);
        Assert.Equal(committedVersion != initialVersion, added == 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_ImmutableChildrenInTheStoredOrder_KeepsTheVersionAndTheJournal(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeHostAsync(user, cancellationToken);
        var (item, initialVersion) = await host.CreateBadgeResourceAsync(user, cancellationToken);

        // Act
        using var accepted = await host.SendAsync(
            item,
            "all",
            BadgeDocument(user, false, "issuer-a"),
            HttpMethod.Put,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var persisted = await host.ReadResourceAsync(item, cancellationToken);
        Assert.Equal(
            initialVersion,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(persisted["meta"], exactMatch: false)["version"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.Equal(1, await host.CountRevisionsAsync(item, cancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Get_CallerDeniedTheBadgeSchema_OmitsTheImmutableChildren(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeHostAsync(user, cancellationToken);
        var (item, _) = await host.CreateBadgeResourceAsync(user, cancellationToken);

        // Act
        using var deniedView = await host.SendAsync(item, "nested-schema-denied", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, deniedView.StatusCode);
        Assert.Null((await BodyAsync(deniedView, cancellationToken))[BadgeSchema]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Put_ChangedImmutableSingularChild_IsRejectedAndLeavesTheResource(
        bool user,
        bool reorder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeHostAsync(user, cancellationToken);
        var (item, _) = await host.CreateBadgeResourceAsync(user, cancellationToken);
        using var accepted = await host.SendAsync(
            item,
            "all",
            BadgeDocument(user, reorder, "issuer-a"),
            HttpMethod.Put,
            cancellationToken);

        var persisted = await host.ReadResourceAsync(item, cancellationToken);
        var count = await host.CountRevisionsAsync(item, cancellationToken);

        // Act
        using var invalid = await host.SendAsync(
            item,
            "all",
            BadgeDocument(user, reorder, "issuer-b"),
            HttpMethod.Put,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("mutability", (string?)(await BodyAsync(invalid, cancellationToken))["scimType"]);
        var after = await host.ReadResourceAsync(item, cancellationToken);
        Assert.Equal((string?)persisted["meta"]?["version"], (string?)after["meta"]?["version"]);
        Assert.True(JsonNode.DeepEquals(persisted[BadgeSchema], after[BadgeSchema]));
        Assert.Equal(count, await host.CountRevisionsAsync(item, cancellationToken));
    }

    private static ScimResourceTypeDefinition BadgeResourceType(
        bool user
    )
    {
        var standard = user
            ? ScimIdentityResourceTypes.User
            : ScimIdentityResourceTypes.Group;

        var extension = new ScimSchemaDefinition(
            BadgeSchema,
            "Badges",
            [
                new ScimAttributeDefinition(
                    "badges",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "serial",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.Immutable),
                    ]),
                new ScimAttributeDefinition(
                    "issuer",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [
                        new ScimAttributeDefinition(
                            "serial",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.Immutable),
                    ]),
            ]);

        return new ScimResourceTypeDefinition(
            standard.Name,
            standard.Endpoint,
            standard.BaseSchema,
            [.. standard.Extensions, new ScimSchemaExtension(extension, false)]);
    }

    private static async Task<ScimSearchHttpTests> StartBadgeHostAsync(
        bool user,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [BadgeResourceType(user)] }, cancellationToken);

        return host;
    }

    private static JsonObject BadgeEntry(
        string serial
    ) => new()
    {
        ["type"] = "work",
        ["serial"] = serial,
    };

    private static JsonObject BadgeDocument(
        bool user,
        bool reverse,
        string issuer
    ) => new()
    {
        ["schemas"] = new JsonArray(
            BadgeResourceType(user)
                .BaseSchema.Id,
            BadgeSchema),
        [user
            ? "userName"
            : "displayName"] = "subject",
        [BadgeSchema] = new JsonObject
        {
            ["badges"] = new JsonArray(
                BadgeEntry(
                    reverse
                        ? "B"
                        : "A"),
                BadgeEntry(
                    reverse
                        ? "A"
                        : "B")),
            ["issuer"] = new JsonObject { ["serial"] = issuer },
        },
    };

    private async Task<(string Item, string Version)> CreateBadgeResourceAsync(
        bool user,
        CancellationToken cancellationToken
    )
    {
        var collection = BadgeResourceType(user)
            .Endpoint
            .Trim('/');

        using var created = await SendAsync(
            collection,
            "all",
            BadgeDocument(user, false, "issuer-a"),
            cancellationToken);

        RequireStatus(created, HttpStatusCode.Created);
        var original = await BodyAsync(created, cancellationToken);
        var item = collection
            + "/"
            + Assert
                .IsType<JsonNode>(original["id"], exactMatch: false)
                .GetValue<string>();

        return (item, Assert
            .IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(original["meta"], exactMatch: false)["version"],
                exactMatch: false)
            .GetValue<string>());
    }

    private async Task<int> CountRevisionsAsync(
        string item,
        CancellationToken cancellationToken
    )
    {
        var id = item[(item.LastIndexOf('/') + 1)..];
        await using var scope = App.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .CountAsync(entry => entry.ResourceId == id, cancellationToken);
    }
}
