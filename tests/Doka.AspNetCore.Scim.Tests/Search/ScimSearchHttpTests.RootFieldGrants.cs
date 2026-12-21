using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on metadata, value paths and restricted fields in reads and root searches.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("meta-location-only", true)]
    [InlineData("meta-no-children", false)]
    public async Task Get_CallerWithOnlyTheLocationOrNoMetadataReadable_ShowsMetadataOnlyWithTheLocation(
        string caller,
        bool locationVisible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var created = await CreateLocationReaderAsync(cancellationToken);

        // Act
        var user = await PageAsync("Users/" + created.Id, caller, cancellationToken);

        // Assert
        Assert.Equal(locationVisible, user.ContainsKey("meta"));
    }

    [Fact]
    public async Task Get_CallerWithOnlyTheLocationReadable_ShowsTheLocationAsTheOnlyMetadata()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var created = await CreateLocationReaderAsync(cancellationToken);

        // Act
        var user = await PageAsync("Users/" + created.Id, "meta-location-only", cancellationToken);

        // Assert
        var field = Assert.Single(Assert.IsType<JsonObject>(user["meta"]));
        Assert.Equal("location", field.Key);
        Assert.Equal(created.Location, (string?)field.Value);
    }

    [Theory]
    [InlineData("meta-location-only", "meta pr")]
    [InlineData("meta-no-children", "meta eq null")]
    public async Task PostSearch_MetaFilterMatchingTheReadRepresentation_ReturnsTheSameRepresentation(
        string caller,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var created = await CreateLocationReaderAsync(cancellationToken);
        var user = await PageAsync("Users/" + created.Id, caller, cancellationToken);

        // Act
        var page = await SearchFromFirstIndexAsync("Users/.search", caller, filter, null, cancellationToken);

        // Assert
        Assert.Equal(1, (int?)page["totalResults"]);
        Assert.True(
            JsonNode.DeepEquals(
                user,
                Assert.Single(
                    page["Resources"]
                        ?.AsArray()
                    ?? [])));
    }

    [Theory]
    [InlineData("meta-location-only", "meta eq null")]
    [InlineData("meta-no-children", "meta pr")]
    public async Task PostSearch_MetaFilterNotMatchingTheReadRepresentation_FindsNothing(
        string caller,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateLocationReaderAsync(cancellationToken);

        // Act
        var page = await SearchFromFirstIndexAsync("Users/.search", caller, filter, null, cancellationToken);

        // Assert
        Assert.Equal(0, (int?)page["totalResults"]);
        Assert.Empty(
            page["Resources"]
                ?.AsArray()
            ?? [null]);
    }

    [Fact]
    public async Task RootPostSearch_ValuePathsOverTypedValuesAndMemberships_FindsTheUserAndTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateAllAsync(
            "Users",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = "work-reader",
                ["emails"] = new JsonArray(
                    new JsonObject
                    {
                        ["type"] = "work",
                        ["value"] = "reader@example.org",
                    }),
            },
            cancellationToken);

        var groupId = await CreateAllAsync(
            "Groups",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = "readers",
                ["members"] = new JsonArray(new JsonObject { ["value"] = id }),
            },
            cancellationToken);

        var filter = $"emails[department pr or type eq \"work\"] or members[department pr or value eq \"{id}\"]";

        // Act
        var page = await SearchFromFirstIndexAsync(".search", "all", filter, null, cancellationToken);

        // Assert
        Assert.Equal(2, (int?)page["totalResults"]);
        Assert.Equal(
            new[] { id, groupId }.Order(StringComparer.Ordinal),
            (page["Resources"]
                    ?.AsArray()
                ?? [])
            .Select(row => (string?)row?["id"])
            .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task RootSearch_ResourceWithARestrictedField_CountsItButOmitsTheField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var shared = await ArrangeSharedDisplayNamesAsync(cancellationToken);

        // Act
        var all = await PageAsync("?startIndex=1", "objectfields", cancellationToken);

        // Assert
        Assert.Equal(2, (int?)all["totalResults"]);
        var rows = all["Resources"]
                ?.AsArray()
            ?? [];

        Assert.Null(
            rows
                .Single(row => (string?)row?["id"] == shared.UserId)?["displayName"]);

        Assert.Equal(
            "shared",
            (string?)rows
                .Single(row => (string?)row?["id"] == shared.GroupId)?["displayName"]);
    }

    [Fact]
    public async Task RootPostSearch_CountOnlyFilterOnAFieldRestrictedForOneResource_CountsOnlyTheReadableMatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeSharedDisplayNamesAsync(cancellationToken);

        // Act
        var result = await SearchFromFirstIndexAsync(
            ".search",
            "objectfields",
            "displayName eq \"shared\"",
            0,
            cancellationToken);

        // Assert
        Assert.Equal(1, (int?)result["totalResults"]);
        Assert.Empty(
            result["Resources"]
                ?.AsArray()
            ?? [null]);
    }

    [Fact]
    public async Task RootPostSearch_FilterOnAFieldRestrictedForOneResource_ReturnsOnlyTheReadableMatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var shared = await ArrangeSharedDisplayNamesAsync(cancellationToken);

        // Act
        var result = await SearchFromFirstIndexAsync(
            ".search",
            "objectfields",
            "displayName eq \"shared\"",
            1,
            cancellationToken);

        // Assert
        Assert.Equal(1, (int?)result["totalResults"]);
        Assert.Equal(
            shared.GroupId,
            (string?)Assert
                .Single(
                    result["Resources"]
                        ?.AsArray()
                    ?? [])?["id"]);
    }

    private async Task<CreatedResource> CreateLocationReaderAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            "Users",
            "alice",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = "location-reader",
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();
        var id = (string?)(await BodyAsync(created, cancellationToken))["id"]
            ?? throw new InvalidOperationException("The user has no id.");

        return new CreatedResource(id, created.Headers.Location?.AbsoluteUri);
    }

    private async Task<string> CreateAllAsync(
        string collection,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(collection, "all", document, cancellationToken);
        created.EnsureSuccessStatusCode();

        return (string?)(await BodyAsync(created, cancellationToken))["id"]
            ?? throw new InvalidOperationException("The resource has no id.");
    }

    /// <summary>Creates a user and a group that share a display name and restricts the fields of the user.</summary>
    private async Task<SharedDisplayNames> ArrangeSharedDisplayNamesAsync(
        CancellationToken cancellationToken
    )
    {
        var userId = await CreateAllAsync(
            "Users",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = "filtered",
                ["displayName"] = "shared",
            },
            cancellationToken);

        var groupId = await CreateAllAsync(
            "Groups",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = "shared",
            },
            cancellationToken);

        App
            .Services
            .GetRequiredService<FixturePolicies>()
            .Restricted
            .Add(userId);

        return new SharedDisplayNames(userId, groupId);
    }

    private async Task<JsonObject> SearchFromFirstIndexAsync(
        string target,
        string caller,
        string filter,
        int? count,
        CancellationToken cancellationToken
    )
    {
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = filter,
            ["startIndex"] = 1,
        };

        if (count is { } size)
        {
            search["count"] = size;
        }

        using var found = await SendAsync(target, caller, search, cancellationToken);
        found.EnsureSuccessStatusCode();

        return await BodyAsync(found, cancellationToken);
    }

    /// <summary>The id and the returned location of a created resource.</summary>
    private sealed record CreatedResource(
        string Id,
        string? Location
    );

    /// <summary>The user with restricted fields and the group that shares its display name.</summary>
    private sealed record SharedDisplayNames(
        string UserId,
        string GroupId
    );
}
