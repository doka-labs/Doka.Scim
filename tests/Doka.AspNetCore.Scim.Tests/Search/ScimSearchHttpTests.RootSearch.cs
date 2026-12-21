using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on searches at the service root across users and groups.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Fact]
    public async Task RootPostSearch_CountOnlyWithACaseInsensitiveUserNameFilter_CountsWithoutResources()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 0,
            ["startIndex"] = 1,
            ["filter"] = "userName eq \"ALICE\"",
        };

        // Act
        using var result = await SendAsync(".search", "alice", search, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var body = await BodyAsync(result, cancellationToken);
        Assert.Equal(1, (int?)body["totalResults"]);
        Assert.Empty(
            body["Resources"]
                ?.AsArray()
            ?? [null]);
    }

    [Fact]
    public async Task List_CallerWithoutTheCollection_ReturnsNotFound()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);

        // Act
        var reply = await ReplyAsync("Users", "forbidden", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
    }

    [Fact]
    public async Task List_CallerWithAnEmptyInventory_ReturnsAZeroTotal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);

        // Act
        var page = await PageAsync("Users?startIndex=1", "empty", cancellationToken);

        // Assert
        Assert.Equal(0, (int?)page["totalResults"]);
    }

    [Fact]
    public async Task PostSearch_CountOnlyInTheBodyAndInTheUri_IsRejectedWithoutScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 0,
        };

        // Act
        using var conflict = await SendAsync("Users/.search?count=0", "alice", search, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, conflict.StatusCode);
        Assert.Null((await BodyAsync(conflict, cancellationToken))["scimType"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RootSearch_SortPathAbsentFromEverySchema_IsRejectedAsInvalidFilter(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["sortBy"] = "undefinedSortAttribute",
        };

        // Act
        using var response = post
            ? await SendAsync(".search", "all", search, cancellationToken)
            : await SendAsync("?sortBy=undefinedSortAttribute", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalidFilter", (string?)(await BodyAsync(response, cancellationToken))["scimType"]);
    }

    [Fact]
    public async Task RootSearch_SortedByUserName_CountsEveryTypeAndOrdersTheUsersFirst()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootInventoryAsync(cancellationToken);

        // Act
        var first = await PageAsync("?sortBy=userName&count=2", "all", cancellationToken);

        // Assert
        Assert.Equal(3, (int?)first["totalResults"]);
        Assert.Equal(["alpha", "zeta"], UserNames(first));
    }

    [Fact]
    public async Task RootSearch_NextCursorSortedByUserName_ReturnsTheGroupLast()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootInventoryAsync(cancellationToken);
        var first = await PageAsync("?sortBy=userName&count=2", "all", cancellationToken);

        // Act
        var next = await PageAsync(
            "?sortBy=userName&count=2&cursor=" + CursorOf(first, "nextCursor"),
            "all",
            cancellationToken);

        // Assert
        Assert.Equal("Group", FirstResourceType(next));
        Assert.Null(next["nextCursor"]);
    }

    [Fact]
    public async Task RootPostSearch_FilterAcrossTypesFromTheSecondIndex_CountsBothAndReturnsTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootInventoryAsync(cancellationToken);
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = "meta.resourceType eq \"Group\" or userName eq \"alpha\"",
            ["startIndex"] = 2,
            ["count"] = 1,
            ["sortBy"] = "userName",
        };

        // Act
        using var filtered = await SendAsync(".search", "all", search, cancellationToken);

        // Assert
        var result = await BodyAsync(filtered, cancellationToken);
        Assert.Equal(2, (int?)result["totalResults"]);
        Assert.Equal("Group", FirstResourceType(result));
    }

    [Theory]
    [InlineData("?sortBy=meta.resourceType&count=1")]
    [InlineData("?sortBy=meta.location&count=1")]
    public async Task RootSearch_SortedByResourceTypeOrLocation_ReturnsTheGroupFirst(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootInventoryAsync(cancellationToken);

        // Act
        var page = await PageAsync(path, "all", cancellationToken);

        // Assert
        Assert.Equal("Group", FirstResourceType(page));
    }

    [Fact]
    public async Task RootSearch_NextCursorSortedByLocation_ReturnsAUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootInventoryAsync(cancellationToken);
        var byUri = await PageAsync("?sortBy=meta.location&count=1", "all", cancellationToken);

        // Act
        var remaining = await PageAsync(
            "?sortBy=meta.location&count=1&cursor=" + CursorOf(byUri, "nextCursor"),
            "all",
            cancellationToken);

        // Assert
        Assert.Equal("User", FirstResourceType(remaining));
    }

    [Fact]
    public async Task RootPostSearch_FilterAndSortBySchemas_CountsTheUsers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootInventoryAsync(cancellationToken);
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = "schemas eq \"" + ScimIdentitySchemas.User.Id + "\"",
            ["sortBy"] = "schemas",
        };

        // Act
        using var schemas = await SendAsync(".search", "all", search, cancellationToken);

        // Assert
        Assert.Equal(2, (int?)(await BodyAsync(schemas, cancellationToken))["totalResults"]);
    }

    [Fact]
    public async Task RootSearch_MetaPresent_CountsEveryResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRootInventoryAsync(cancellationToken);

        // Act
        var present = await PageAsync("?filter=meta%20pr", "all", cancellationToken);

        // Assert
        Assert.Equal(3, (int?)present["totalResults"]);
    }

    [Fact]
    public async Task RootPostSearch_FilterAndSortByTheGroupLocation_FindsOnlyTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await ArrangeRootInventoryAsync(cancellationToken);
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = "meta.location eq " + JsonSerializer.Serialize(location),
            ["sortBy"] = "meta.location",
        };

        // Act
        using var byLocation = await SendAsync(".search", "all", search, cancellationToken);

        // Assert
        var result = await BodyAsync(byLocation, cancellationToken);
        Assert.Equal(1, (int?)result["totalResults"]);
        Assert.Equal("Group", FirstResourceType(result));
    }

    [Fact]
    public async Task RootSearch_GroupCursorBudgetBelowOneCursor_Returns503WithoutANextCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .GroupCursorBytes = 1;

        // Act
        var reply = await host.ReplyAsync("?count=1", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.False(reply.Body.ContainsKey("nextCursor"));
    }

    [Fact]
    public async Task RootSearch_ReferenceOnlyGroupCursor_StoresThePositionAndItsProofWithTheIssuedDeadline()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        host.ArrangeReferenceOnlyGroupCursors();

        // Act
        await host.PageAsync("?count=1", "cap-time", cancellationToken);

        // Assert
        var expiry = clock.Now.AddSeconds(7)
            .UtcTicks;

        Assert.Equal(2, (await host.ReadCursorExpiriesAsync(cancellationToken)).Count(ticks => ticks == expiry));
    }

    [Fact]
    public async Task RootSearch_ContinuationAtTheGroupLifetime_IsRejectedAsExpiredCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        host.ArrangeReferenceOnlyGroupCursors();
        var next = CursorOf(await host.PageAsync("?count=1", "cap-time", cancellationToken), "nextCursor");
        clock.Now += TimeSpan.FromSeconds(7);

        // Act
        var reply = await host.ReplyAsync("?count=1&cursor=" + next, "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("expiredCursor", reply.ScimType);
    }

    private static string? FirstResourceType(
        JsonObject page
    ) => (string?)page["Resources"]?[0]?["meta"]?["resourceType"];

    /// <summary>Creates the users zeta and alpha and the group Example; returns the location of the group.</summary>
    private async Task<string> ArrangeRootInventoryAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "zeta", "alpha");
        using var created = await SendAsync(
            "Groups",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = "Example",
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();

        return (string?)(await BodyAsync(created, cancellationToken))["meta"]?["location"]
            ?? throw new InvalidOperationException("The group has no location.");
    }

    /// <summary>Lets group cursors keep only a reference, with a group lifetime of seven seconds.</summary>
    private void ArrangeReferenceOnlyGroupCursors()
    {
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.GroupCursorBytes = 2048;
        settings.GroupReferenceOnly = true;
        settings.GroupLifetime = TimeSpan.FromSeconds(7);
    }
}
