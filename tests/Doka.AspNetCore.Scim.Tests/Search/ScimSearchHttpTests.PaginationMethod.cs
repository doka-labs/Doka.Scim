using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on the pagination methods discovery publishes and searches accept when grants and service disagree.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private static ScimResourceCatalog UsersAndGroups { get; } =
        new([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

    [Fact]
    public async Task ServiceProviderConfig_SourceRebindDuringGroupGrantResolution_ReturnsNotFoundWithoutPagination()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .RebindDuringGroupSearch = "another-source";

        // Act
        using var response = await SendAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await BodyAsync(response, cancellationToken))["pagination"]);
        Assert.Null(response.Content.Headers.ContentLocation);
    }

    [Fact]
    public async Task ServiceProviderConfig_TimeoutHiddenDuringGroupGrantResolution_PublishesCursorsWithoutTimeout()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeHiddenDuringGroupSearchAsync("pagination.cursorTimeout", cancellationToken);

        // Act
        var reply = await ReplyAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var pagination = Assert.IsType<JsonObject>(reply.Body["pagination"]);
        Assert.Null(pagination["cursorTimeout"]);
        Assert.True((bool?)pagination["cursor"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_IndexHiddenDuringGroupGrantResolution_OmitsThePagination()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeHiddenDuringGroupSearchAsync("pagination.index", cancellationToken);

        // Act
        var reply = await ReplyAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Null(reply.Body["pagination"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_EtagHiddenDuringGroupGrantResolution_ReturnsNotFoundWithoutPagination()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeHiddenDuringGroupSearchAsync("etag.supported", cancellationToken);

        // Act
        var reply = await ReplyAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
        Assert.Null(reply.Body["pagination"]);
    }

    [Theory]
    [InlineData("forbidden")]
    [InlineData("empty-catalog")]
    public async Task List_CallerWithoutSearchableCollections_ReturnsNotFound(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var reply = await ReplyAsync("Users", actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
    }

    [Theory]
    [InlineData("forbidden")]
    [InlineData("empty-catalog")]
    public async Task ServiceProviderConfig_CallerWithoutSearchableCollections_PublishesNoFilterOrPaginationDefaults(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var config = await PageAsync("ServiceProviderConfig", actor, cancellationToken);

        // Assert
        Assert.False((bool?)config["filter"]?["supported"]);
        Assert.Equal(1000, (int?)config["filter"]?["maxResults"]);
        var paging = Assert.IsType<JsonObject>(config["pagination"]);
        Assert.False((bool?)paging["cursor"]);
        Assert.False((bool?)paging["index"]);
        Assert.False(paging.ContainsKey("defaultPaginationMethod"));
        Assert.False(paging.ContainsKey("maxPageSize"));
        Assert.False(paging.ContainsKey("cursorTimeout"));
    }

    [Theory]
    [InlineData(false, false, ScimFeatureState.Active)]
    [InlineData(true, false, ScimFeatureState.Active)]
    [InlineData(false, true, ScimFeatureState.MissingPrerequisite)]
    public async Task InspectAsync_RootSearchOverTypesWithOrWithoutASharedPaginationMethod_ReportsTheRootState(
        bool cursorOnly,
        bool disjoint,
        ScimFeatureState expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootPaginationAsync(cursorOnly, disjoint, cancellationToken);

        // Act
        var diagnostics = await InspectAsync(UsersAndGroups, cancellationToken);

        // Assert
        Assert.Equal(
            expected,
            Assert.Single(diagnostics, row => row.Feature == "search.root")
                .State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RootSearch_TypesWithoutASharedPaginationMethod_Returns503(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootPaginationAsync(false, true, cancellationToken);

        // Act
        using var first = await SendRootPageAsync(post, null, string.Empty, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
    }

    [Theory]
    [InlineData(false, true, "cursor")]
    [InlineData(true, true, "cursor")]
    [InlineData(false, false, "startIndex")]
    [InlineData(true, false, "startIndex")]
    public async Task RootSearch_SecondPageByTheSharedMethod_ReturnsTheOtherTypeAsTheLastPage(
        bool post,
        bool cursorOnly,
        string selector
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootPaginationAsync(cursorOnly, false, cancellationToken);
        var firstPage = await ReadRootPageAsync(post, null, string.Empty, cancellationToken);

        // Act
        var secondPage = await ReadRootPageAsync(
            post,
            selector,
            (string?)firstPage["nextCursor"] ?? string.Empty,
            cancellationToken);

        // Assert
        Assert.Equal(
            ["Group", "User"],
            new[] { firstPage, secondPage }
                .Select(SingleResourceType)
                .Order(StringComparer.Ordinal));

        Assert.Null(secondPage["nextCursor"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RootSearch_FirstPageWithOnlyAnOffsetSharedByTheTypes_LinksNoNextCursor(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootPaginationAsync(false, false, cancellationToken);

        // Act
        var firstPage = await ReadRootPageAsync(post, null, string.Empty, cancellationToken);

        // Assert
        Assert.Null(firstPage["nextCursor"]);
    }

    [Theory]
    [InlineData(false, true, "startIndex")]
    [InlineData(true, true, "startIndex")]
    [InlineData(false, false, "cursor")]
    [InlineData(true, false, "cursor")]
    public async Task RootSearch_PageByAMethodTheTypesDoNotShare_IsRejected(
        bool post,
        bool cursorOnly,
        string selector
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootPaginationAsync(cursorOnly, false, cancellationToken);
        await ReadRootPageAsync(post, null, string.Empty, cancellationToken);

        // Act
        using var forbiddenMethod = await SendRootPageAsync(post, selector, string.Empty, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, forbiddenMethod.StatusCode);
    }

    [Fact]
    public async Task InspectAsync_RootSearchOverTypesWithDistinctPageLimits_IsActive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootMemberAndGroupAsync(cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .GroupMaximumPageSize = 1;

        // Act
        var diagnostics = await InspectAsync(UsersAndGroups, cancellationToken);

        // Assert
        Assert.Equal(
            ScimFeatureState.Active,
            Assert.Single(diagnostics, row => row.Feature == "search.root")
                .State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RootSearch_CursorWalkOverTypesWithDistinctPageLimits_ReturnsBothTypesOnTwoPages(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootMemberAndGroupAsync(cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .GroupMaximumPageSize = 1;

        // Act
        // WHY: The second page continues from the cursor of the first, so the walk is one ordered sequence.
        var first = await ReadRootCursorPageAsync(post, string.Empty, cancellationToken);
        var second = await ReadRootCursorPageAsync(post, CursorOf(first, "nextCursor"), cancellationToken);

        // Assert
        Assert.Equal(
            ["Group", "User"],
            new[] { first, second }
                .Select(SingleResourceType)
                .Order(StringComparer.Ordinal));

        Assert.Null(second["nextCursor"]);
    }

    [Fact]
    public async Task RootPostSearch_GroupsUnreadableBehindAnInactiveEntraProfile_ReturnsTheVisibleUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeUnreadableEntraGroupsAsync(cancellationToken);

        // Act
        using var root = await SendAsync(
            ".search",
            "cap-time",
            new JsonObject { ["schemas"] = new JsonArray(SearchSchema) },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        var resources = (await BodyAsync(root, cancellationToken))["Resources"]
            ?.AsArray()
            ?? [];

        Assert.Equal(
            "visible",
            (string?)Assert
                .Single(resources)?["userName"]);
    }

    [Fact]
    public async Task List_GroupsUnreadableBehindAnInactiveEntraProfile_ReturnsNotFound()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeUnreadableEntraGroupsAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync("Groups", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
    }

    [Fact]
    public async Task InspectAsync_InactiveEntraBindingOfGroups_ReportsGroupsAndRootMissingAndUsersActive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .GroupEntraSource = "source";

        // Act
        var rows = await InspectAsync(UsersAndGroups, cancellationToken);

        // Assert
        Assert.Contains(rows, row => row is { Feature: "search.collection.User", State: ScimFeatureState.Active });
        Assert.Contains(
            rows,
            row => row is { Feature: "search.collection.Group", State: ScimFeatureState.MissingPrerequisite });

        Assert.Contains(rows, row => row is { Feature: "search.root", State: ScimFeatureState.MissingPrerequisite });
    }

    [Fact]
    public async Task List_GroupsWithAnInactiveEntraBinding_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .GroupEntraSource = "source";

        // Act
        var reply = await ReplyAsync("Groups", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [InlineData("other-source", false)]
    [InlineData("source", true)]
    public async Task ServiceProviderConfig_EntraBindingThatAppliesToNoSearchGrant_PublishesCursorPagination(
        string source,
        bool hideGroup
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.GroupEntraSource = source;
        settings.HideGroupSchema = hideGroup;

        // Act
        var reply = await ReplyAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.True(
            (bool?)reply
                .Body["pagination"]?["cursor"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_InactiveEntraBindingOfAnApplicableGrant_Returns503AsAScimError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .GroupEntraSource = "source";

        // Act
        var reply = await ReplyAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.Equal("503", (string?)reply.Body["status"]);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            (string?)Assert.Single(
                reply
                    .Body["schemas"]
                    ?.AsArray()
                ?? []));
    }

    private static string? SingleResourceType(
        JsonObject page
    ) => (string?)(page["Resources"]
                ?.AsArray()
            ?? [])
        .Single()?["meta"]?["resourceType"];

    private static ClaimsPrincipal CapTimeCaller()
        => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "cap-time")], "host"));

    private Task<IReadOnlyList<ScimFeatureDiagnostic>> InspectAsync(
        ScimResourceCatalog catalog,
        CancellationToken cancellationToken
    ) => ScimSearchHosting.InspectAsync(App.Services, CapTimeCaller(), catalog, cancellationToken);

    /// <summary>Reads the configuration once and hides the field while the group search grant is resolved.</summary>
    private async Task ArrangeHiddenDuringGroupSearchAsync(
        string hidden,
        CancellationToken cancellationToken
    )
    {
        var baseline = await PageAsync("ServiceProviderConfig", "cap-time", cancellationToken);
        if (baseline["pagination"]?["cursorTimeout"] is null)
        {
            throw new InvalidOperationException("The baseline configuration publishes no cursor timeout.");
        }

        App.Services.GetRequiredService<FixturePolicies>()
            .HideDuringGroupSearch = hidden;
    }

    private async Task ArrangeRootMemberAndGroupAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateAsync("root-member", cancellationToken);
        using var created = await SendAsync(
            "Groups",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = "root-group",
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Creates a user and a group and lets the groups offer only cursors, or the users only cursors when the methods
    /// are disjoint.
    /// </summary>
    private async Task ArrangeRootPaginationAsync(
        bool cursorOnly,
        bool disjoint,
        CancellationToken cancellationToken
    )
    {
        await ArrangeRootMemberAndGroupAsync(cancellationToken);
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.GroupHasCursor = cursorOnly;
        settings.UserHasOffset = !disjoint && !cursorOnly;
    }

    private Task<HttpResponseMessage> SendRootPageAsync(
        bool post,
        string? selector,
        string cursor,
        CancellationToken cancellationToken
    )
    {
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 1,
        };

        if (selector == "cursor")
        {
            body["cursor"] = cursor;
        }

        if (selector == "startIndex")
        {
            body["startIndex"] = 2;
        }

        return post
            ? SendAsync(".search", "cap-time", body, cancellationToken)
            : SendAsync(
                selector switch
                {
                    "cursor" => "?count=1&cursor=" + Uri.EscapeDataString(cursor),
                    "startIndex" => "?count=1&startIndex=2",
                    _ => "?count=1",
                },
                "cap-time",
                cancellationToken);
    }

    private async Task<JsonObject> ReadRootPageAsync(
        bool post,
        string? selector,
        string cursor,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendRootPageAsync(post, selector, cursor, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }

    private async Task<JsonObject> ReadRootCursorPageAsync(
        bool post,
        string cursor,
        CancellationToken cancellationToken
    )
    {
        using var response = post
            ? await SendAsync(
                ".search",
                "cap-time",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(SearchSchema),
                    ["cursor"] = cursor,
                },
                cancellationToken)
            : await SendAsync("?cursor=" + Uri.EscapeDataString(cursor), "cap-time", cancellationToken);

        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }

    /// <summary>Creates the user visible and hides the groups behind an inactive Entra profile of the source.</summary>
    private async Task ArrangeUnreadableEntraGroupsAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateAsync("visible", cancellationToken);
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.GroupEntraSource = "source";
        settings.DenyGroupIdentity = true;
    }
}
