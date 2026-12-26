namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private const string BadgeSchema = "urn:example:params:scim:schemas:extension:badge:2.0";

    // WHY: Only the actor with every field grant sees the assigned child; each entry names the code it reads and the
    // codes it writes through a patch selecting the attributes or excluding them.
    private static readonly AssignedAlwaysActor[] s_assignedAlwaysActors =
    [
        new("all", "assigned", "all-attributes", "all-excludedAttributes"),
        new("nested-child-denied", null, null, null),
        new("nested-parent-denied", null, null, null),
        new("nested-schema-denied", null, null, null),
    ];

    public static TheoryData<bool, bool, string, bool> ProtectedBadgeSortRequests
    {
        get
        {
            var data = new TheoryData<bool, bool, string, bool>();
            foreach (var (protectedParent, protectedPrimary) in new[] { (true, false), (false, true), (false, false) })
            {
                foreach (var collection in new[] { "Users", "" })
                {
                    data.Add(protectedParent, protectedPrimary, collection, false);
                    data.Add(protectedParent, protectedPrimary, collection, true);
                }
            }

            return data;
        }
    }

    public static TheoryData<bool, string, string, string, string?> AssignedAlwaysReads
    {
        get
        {
            var data = new TheoryData<bool, string, string, string, string?>();
            foreach (var route in new[] { "item", "get-search", "post-search" })
            {
                foreach (var user in new[] { true, false })
                {
                    foreach (var actor in s_assignedAlwaysActors)
                    {
                        data.Add(user, route, actor.Name, "attributes", actor.ReadCode);
                        data.Add(user, route, actor.Name, "excludedAttributes", actor.ReadCode);
                    }
                }
            }

            return data;
        }
    }

    public static TheoryData<bool, string, string, string?> AssignedAlwaysPatches
    {
        get
        {
            var data = new TheoryData<bool, string, string, string?>();
            foreach (var user in new[] { true, false })
            {
                foreach (var actor in s_assignedAlwaysActors)
                {
                    data.Add(user, actor.Name, "attributes", actor.SelectedCode);
                    data.Add(user, actor.Name, "excludedAttributes", actor.ExcludedCode);
                }
            }

            return data;
        }
    }

    public static TheoryData<bool, string> AssignedAlwaysActors
    {
        get
        {
            var data = new TheoryData<bool, string>();
            foreach (var user in new[] { true, false })
            {
                foreach (var actor in s_assignedAlwaysActors)
                {
                    data.Add(user, actor.Name);
                }
            }

            return data;
        }
    }

    public static TheoryData<bool, string, string> SchemaDeniedSelections
    {
        get
        {
            var data = new TheoryData<bool, string, string>();
            foreach (var route in new[] { "item", "get-search", "post-search", "patch" })
            {
                foreach (var user in new[] { true, false })
                {
                    data.Add(user, route, "attributes");
                    data.Add(user, route, "excludedAttributes");
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(ProtectedBadgeSortRequests))]
    public async Task Search_SortByALabelBesideProtectedBooleanInputs_ForbidsOnlyProtectedOrderingInputs(
        bool protectedParent,
        bool protectedPrimary,
        string collection,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeSortHostAsync(protectedParent, protectedPrimary, cancellationToken);

        var expected = protectedParent || protectedPrimary
            ? HttpStatusCode.Forbidden
            : HttpStatusCode.OK;

        // Act
        using var response = await host.SendBadgeSortAsync(collection, post, cancellationToken);

        // Assert
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("Users", false)]
    [InlineData("Users", true)]
    [InlineData("", false)]
    [InlineData("", true)]
    public async Task Search_SortByALabelBesideAnUnsetPrimary_OrdersByTheFirstLabel(
        string collection,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartBadgeSortHostAsync(false, false, cancellationToken);
        await host.CreateBadgeLabelUsersAsync(cancellationToken);

        // Act
        using var response = await host.SendBadgeSortAsync(collection, post, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = Assert
            .IsType<JsonNode>((await BodyAsync(response, cancellationToken))["Resources"], exactMatch: false)
            .AsArray();

        Assert.Equal(
            ["beta", "alpha"],
            items.Select(item => (string?)Assert
                .IsType<JsonNode>(item, exactMatch: false)["userName"]));
    }

    [Theory]
    [InlineData(true, "eq", "code")]
    [InlineData(true, "ne", "label")]
    [InlineData(false, "eq", "code")]
    [InlineData(false, "ne", "label")]
    public async Task Search_NullComparisonOnAComplexExtension_CountsOnlyVisibleValues(
        bool post,
        string comparison,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartNullComparisonHostAsync(cancellationToken);
        var filter = BadgeSchema + ":badge " + comparison + " null";

        // Act
        using var result = post
            ? await host.SendAsync(
                "Users/.search",
                "nested-child-denied",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(SearchSchema),
                    ["filter"] = filter,
                    ["startIndex"] = 1,
                },
                cancellationToken)
            : await host.SendAsync(
                "Users?startIndex=1&filter=" + Uri.EscapeDataString(filter),
                "nested-child-denied",
                cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var page = await BodyAsync(result, cancellationToken);
        Assert.Equal(1, (int?)page["totalResults"]);
        var item = Assert.Single(
            Assert
                .IsType<JsonNode>(page["Resources"], exactMatch: false)
                .AsArray());

        Assert.Equal(
            expected,
            (string?)Assert
                .IsType<JsonNode>(item, exactMatch: false)["userName"]);

        Assert.Null(item[BadgeSchema]?["badge"]?["code"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_ResourceWithAnAssignedAlwaysChild_ReturnsBothChildren(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = AssignedAlwaysType(user);
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);

        // Act
        using var created = await host.SendAsync(
            type.Endpoint.Trim('/'),
            "all",
            AssignedAlwaysDocument(type, user),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var original = await BodyAsync(created, cancellationToken);
        Assert.Equal("assigned", (string?)original[BadgeSchema]?["badge"]?["code"]);
        Assert.Equal("sibling", (string?)original[BadgeSchema]?["badge"]?["label"]);
    }

    [Theory]
    [MemberData(nameof(AssignedAlwaysReads))]
    public async Task Request_ClientSelectionAroundAnAssignedAlwaysChild_ReturnsTheChildOnlyWithinFieldGrants(
        bool user,
        string route,
        string actor,
        string parameter,
        string? badgeCode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = AssignedAlwaysType(user);
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);
        var id = await host.CreateAssignedAlwaysResourceAsync(type, user, cancellationToken);

        // Act
        using var response = await host.SendAssignedAlwaysSelectionAsync(
            new AssignedAlwaysSelection(type.Endpoint.Trim('/'), id, route, actor, parameter, "assigned"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response, cancellationToken);
        var item = route == "item"
            ? body
            : Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(body["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)
                .AsObject();

        Assert.Equal(id, (string?)item["id"]);
        AssertAssignedAlwaysBadge(item, badgeCode);
    }

    [Theory]
    [MemberData(nameof(AssignedAlwaysPatches))]
    public async Task Patch_ClientSelectionAroundAnAssignedAlwaysChild_ReturnsTheWrittenChildOnlyWithinFieldGrants(
        bool user,
        string actor,
        string parameter,
        string? badgeCode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = AssignedAlwaysType(user);
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);
        var id = await host.CreateAssignedAlwaysResourceAsync(type, user, cancellationToken);
        var code = actor + "-" + parameter;

        // Act
        using var response = await host.SendAssignedAlwaysSelectionAsync(
            new AssignedAlwaysSelection(type.Endpoint.Trim('/'), id, "patch", actor, parameter, code),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        var item = await BodyAsync(response, cancellationToken);
        Assert.Equal(id, (string?)item["id"]);
        AssertAssignedAlwaysBadge(item, badgeCode);
    }

    [Theory]
    [MemberData(nameof(SchemaDeniedSelections))]
    public async Task Request_SchemaDeniedAroundAnAssignedAlwaysChild_OmitsTheExtensionSchema(
        bool user,
        string route,
        string parameter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = AssignedAlwaysType(user);
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);
        var id = await host.CreateAssignedAlwaysResourceAsync(type, user, cancellationToken);

        // Act
        using var response = await host.SendAssignedAlwaysSelectionAsync(
            new AssignedAlwaysSelection(
                type.Endpoint.Trim('/'),
                id,
                route,
                "nested-schema-denied",
                parameter,
                "nested-schema-denied-" + parameter),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response, cancellationToken);
        var item = route is "item" or "patch"
            ? body
            : Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(body["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)
                .AsObject();

        Assert.False(item.ContainsKey(BadgeSchema));
        Assert.DoesNotContain(
            BadgeSchema,
            Assert
                .IsType<JsonNode>(item["schemas"], exactMatch: false)
                .AsArray()
                .Select(schema => (string?)schema));
    }

    [Theory]
    [MemberData(nameof(AssignedAlwaysActors))]
    public async Task Patch_ExcludedAttributesAroundAnAssignedAlwaysChild_ReturnsTheETagAsTheVersion(
        bool user,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = AssignedAlwaysType(user);
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);
        var id = await host.CreateAssignedAlwaysResourceAsync(type, user, cancellationToken);

        // Act
        using var response = await host.SendAssignedAlwaysSelectionAsync(
            new AssignedAlwaysSelection(
                type.Endpoint.Trim('/'),
                id,
                "patch",
                actor,
                "excludedAttributes",
                actor + "-excludedAttributes"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = await BodyAsync(response, cancellationToken);
        Assert.Equal(response.Headers.ETag?.ToString(), (string?)item["meta"]?["version"]);
    }

    private static async Task<ScimSearchHttpTests> StartBadgeSortHostAsync(
        bool protectedParent,
        bool protectedPrimary,
        CancellationToken cancellationToken
    )
    {
        var user = ScimIdentityResourceTypes.User;
        var extension = new ScimSchemaDefinition(
            BadgeSchema,
            "Badge",
            [
                new ScimAttributeDefinition(
                    "badges",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    requiresProtectedStorage: protectedParent,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "primary",
                            ScimAttributeType.Boolean,
                            requiresProtectedStorage: protectedPrimary),
                    ]),
            ]);

        var type = new ScimResourceTypeDefinition(
            user.Name,
            user.Endpoint,
            user.BaseSchema,
            [new ScimSchemaExtension(extension, false)]);

        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions { ResourceTypes = [type, ScimIdentityResourceTypes.Group] },
            cancellationToken);

        return host;
    }

    private async Task CreateBadgeLabelUsersAsync(
        CancellationToken cancellationToken
    )
    {
        foreach (var (name, first, second) in new[] { ("alpha", "z", "a"), ("beta", "b", "y") })
        {
            using var created = await SendAsync(
                "Users",
                "all",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(ScimIdentityResourceTypes.User.BaseSchema.Id, BadgeSchema),
                    ["userName"] = name,
                    [BadgeSchema] = new JsonObject
                    {
                        ["badges"] = new JsonArray(
                            new JsonObject { ["label"] = first },
                            new JsonObject { ["label"] = second }),
                    },
                },
                cancellationToken);

            RequireStatus(created, HttpStatusCode.Created);
        }
    }

    private Task<HttpResponseMessage> SendBadgeSortAsync(
        string collection,
        bool post,
        CancellationToken cancellationToken
    )
    {
        const string sort = BadgeSchema + ":badges.label";
        if (!post)
        {
            return SendAsync(collection + "?sortBy=" + Uri.EscapeDataString(sort), "all", cancellationToken);
        }

        return SendAsync(
            collection.Length == 0
                ? ".search"
                : collection + "/.search",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(SearchSchema),
                ["sortBy"] = sort,
            },
            cancellationToken);
    }

    private static async Task<ScimSearchHttpTests> StartNullComparisonHostAsync(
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
                    subAttributes:
                    [
                        new ScimAttributeDefinition("code", ScimAttributeType.Text),
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    ]),
            ]);

        var type = new ScimResourceTypeDefinition(
            user.Name,
            user.Endpoint,
            user.BaseSchema,
            [new ScimSchemaExtension(extension, false)]);

        var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { ResourceTypes = [type] }, cancellationToken);
        foreach (var child in new[] { "code", "label" })
        {
            using var created = await host.SendAsync(
                "Users",
                "all",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(user.BaseSchema.Id, BadgeSchema),
                    ["userName"] = child,
                    [BadgeSchema] = new JsonObject { ["badge"] = new JsonObject { [child] = "assigned" } },
                },
                cancellationToken);

            RequireStatus(created, HttpStatusCode.Created);
        }

        return host;
    }

    private static ScimResourceTypeDefinition AssignedAlwaysType(
        bool user
    )
    {
        var standard = user
            ? ScimIdentityResourceTypes.User
            : ScimIdentityResourceTypes.Group;

        var extension = new ScimSchemaDefinition(
            BadgeSchema,
            "Badge",
            [
                new ScimAttributeDefinition(
                    "badge",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("code", ScimAttributeType.Text, returned: ScimReturned.Always),
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    ]),
            ]);

        return new ScimResourceTypeDefinition(
            standard.Name,
            standard.Endpoint,
            standard.BaseSchema,
            [.. standard.Extensions, new ScimSchemaExtension(extension, false)]);
    }

    private static JsonObject AssignedAlwaysDocument(
        ScimResourceTypeDefinition type,
        bool user
    ) => new()
    {
        ["schemas"] = new JsonArray(type.BaseSchema.Id, BadgeSchema),
        [user
            ? "userName"
            : "displayName"] = "subject",
        [BadgeSchema] = new JsonObject
        {
            ["badge"] = new JsonObject
            {
                ["code"] = "assigned",
                ["label"] = "sibling",
            },
        },
    };

    private async Task<string> CreateAssignedAlwaysResourceAsync(
        ScimResourceTypeDefinition type,
        bool user,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            type.Endpoint.Trim('/'),
            "all",
            AssignedAlwaysDocument(type, user),
            cancellationToken);

        RequireStatus(created, HttpStatusCode.Created);

        return Assert
            .IsType<JsonNode>((await BodyAsync(created, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();
    }

    private async Task<HttpResponseMessage> SendAssignedAlwaysSelectionAsync(
        AssignedAlwaysSelection selection,
        CancellationToken cancellationToken
    )
    {
        var value = selection.Parameter == "attributes"
            ? "id"
            : BadgeSchema + ":badge";

        var path = selection.Route is "item" or "patch"
            ? selection.Collection + "/" + selection.Id
            : selection.Collection;

        var query = path + "?" + selection.Parameter + "=" + Uri.EscapeDataString(value);
        var changedPath = selection.Actor == "nested-schema-denied"
            ? "displayName"
            : BadgeSchema + ":badge.code";

        return selection.Route switch
        {
            "post-search" => await SendAsync(
                selection.Collection + "/.search",
                selection.Actor,
                new JsonObject
                {
                    ["schemas"] = new JsonArray(SearchSchema),
                    [selection.Parameter] = new JsonArray(value),
                },
                cancellationToken),
            "patch" => await SendAsync(
                query,
                selection.Actor,
                new JsonObject
                {
                    ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                    ["Operations"] = new JsonArray(
                        new JsonObject
                        {
                            ["op"] = "replace",
                            ["path"] = changedPath,
                            ["value"] = selection.Code,
                        }),
                },
                HttpMethod.Patch,
                cancellationToken),
            _ => await SendAsync(query, selection.Actor, cancellationToken),
        };
    }

    private static void AssertAssignedAlwaysBadge(
        JsonObject item,
        string? code
    )
    {
        var badge = item[BadgeSchema]?["badge"];
        Assert.Equal(code, (string?)badge?["code"]);
        Assert.Null(badge?["label"]);
        Assert.Equal(code is null, badge is null);
    }

    private sealed record AssignedAlwaysSelection(
        string Collection,
        string Id,
        string Route,
        string Actor,
        string Parameter,
        string Code
    );

    /// <summary>An actor of the assigned always cases with the badge codes it reads and writes.</summary>
    private sealed record AssignedAlwaysActor(
        string Name,
        string? ReadCode,
        string? SelectedCode,
        string? ExcludedCode
    );
}
