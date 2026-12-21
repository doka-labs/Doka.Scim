using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on the collection, inventory and schema scope of reads and counts.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private static string EnterpriseSchemaId => ScimIdentitySchemas.EnterpriseUser.Id;

    [Theory]
    [InlineData("GET", "Users", "If-None-Match", "*", 304)]
    [InlineData("HEAD", "Users", "If-None-Match", "*", 304)]
    [InlineData("GET", "Users", "If-Match", "*", 200)]
    [InlineData("GET", "Users", "If-Match", "\"missing\"", 412)]
    [InlineData("GET", "Users?count=broken", "If-None-Match", "*", 400)]
    [InlineData("GET", "ServiceProviderConfig", "If-None-Match", "*", 304)]
    [InlineData("HEAD", "Schemas", "If-None-Match", "*", 304)]
    [InlineData("GET", "ResourceTypes", "If-Match", "\"missing\"", 412)]
    [InlineData("GET", "ResourceTypes/Unknown", "If-None-Match", "*", 404)]
    [InlineData("GET", "Schemas?filter=abc", "If-None-Match", "*", 403)]
    public async Task Read_ConditionalHeader_IsEvaluatedAgainstTheAuthorizedRepresentation(
        string method,
        string target,
        string header,
        string condition,
        int expected
    )
    {
        // Arrange
        using var request = ConditionalRequest(method, target, header, condition);

        // Act
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, (int)response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "Users")]
    [InlineData("HEAD", "Users")]
    [InlineData("GET", "ServiceProviderConfig")]
    [InlineData("HEAD", "Schemas")]
    public async Task Read_MatchingIfNoneMatch_ReturnsNotModifiedWithoutBodyVaryingByAcceptAndUnstored(
        string method,
        string target
    )
    {
        // Arrange
        using var request = ConditionalRequest(method, target, "If-None-Match", "*");

        // Act
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Contains("Accept", response.Headers.Vary);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task PostUser_ScopeRestrictedCreator_ReturnsOnlyTheReadableSourceViewWithATag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync("Users", "scope-restricted", ScopedUserDocument(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.NotNull(created.Headers.ETag);
        AssertScopeRestrictedView(await BodyAsync(created, cancellationToken));
    }

    [Fact]
    public async Task Get_ScopeRestrictedCaller_ReturnsOnlyTheReadableSourceView()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await ArrangeScopedUserAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync("Users/" + id, "scope-restricted", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        AssertScopeRestrictedView(reply.Body);
    }

    [Theory]
    [InlineData("Users?startIndex=1")]
    [InlineData("Users?startIndex=1&filter=userName%20eq%20%22visible-login%22&sortBy=userName")]
    public async Task List_ScopeRestrictedCaller_ReturnsOnlyTheReadableSourceView(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeScopedUserAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync(path, "scope-restricted", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var item = Assert.Single(
            reply
                .Body["Resources"]
                ?.AsArray()
            ?? []);

        AssertScopeRestrictedView(Assert.IsType<JsonObject>(item));
    }

    [Theory]
    [InlineData("Users?startIndex=1&count=0&filter=displayName%20eq%20%22private-name%22")]
    [InlineData("Users?startIndex=1&sortBy=name.givenName")]
    public async Task List_ScopeRestrictedFilterOrSortOnAnUnreadableField_IsForbiddenWithoutATotal(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeScopedUserAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync(path, "scope-restricted", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
        Assert.False(reply.Body.ContainsKey("totalResults"));
    }

    [Theory]
    [InlineData(true, "alice", "csv-cost-center", 0)]
    [InlineData(false, "alice", "csv-cost-center", 0)]
    [InlineData(true, "csv-source", "csv-cost-center", 1)]
    [InlineData(false, "csv-source", "csv-cost-center", 1)]
    [InlineData(true, "alice", "foreign-cost-center", 0)]
    [InlineData(false, "alice", "foreign-cost-center", 0)]
    [InlineData(true, "other-tenant", "foreign-cost-center", 1)]
    [InlineData(false, "other-tenant", "foreign-cost-center", 1)]
    [InlineData(true, "alice", "has-extension", 1)]
    [InlineData(false, "alice", "has-extension", 1)]
    [InlineData(true, "scope-restricted", "has-extension", 0)]
    [InlineData(false, "scope-restricted", "has-extension", 0)]
    [InlineData(true, "scope-restricted", "lacks-extension", 1)]
    [InlineData(false, "scope-restricted", "lacks-extension", 1)]
    public async Task PostSearch_CountOnlyAcrossInventories_CountsOnlyTheCallersReadableMatches(
        bool offset,
        string actor,
        string filter,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeSharedLoginsAsync(cancellationToken);
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 0,
            ["filter"] = InventoryFilter(filter),
            [offset
                ? "startIndex"
                : "cursor"] = offset
                ? 1
                : string.Empty,
        };

        // Act
        using var response = await SendAsync("Users/.search", actor, search, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await BodyAsync(response, cancellationToken);
        Assert.Equal(expected, (int?)page["totalResults"]);
        Assert.Empty(
            page["Resources"]
                ?.AsArray()
            ?? [null]);
    }

    /// <summary>
    /// Asserts that the resource shows only what the restricted scope may read: the login, the family name and the
    /// location, without the display name, the given name, the enterprise extension or the other metadata.
    /// </summary>
    private static void AssertScopeRestrictedView(
        JsonObject resource
    )
    {
        Assert.Equal("visible-login", (string?)resource["userName"]);
        Assert.Equal("public-family", (string?)resource["name"]?["familyName"]);
        Assert.False(resource.ContainsKey("displayName"));
        Assert.Null(resource["name"]?["givenName"]);
        Assert.Null(resource[EnterpriseSchemaId]);
        Assert.DoesNotContain(
            EnterpriseSchemaId,
            (resource["schemas"]
                    ?.AsArray()
                ?? []).Select(value => (string?)value));

        Assert.NotNull(resource["meta"]?["location"]);
        Assert.Null(resource["meta"]?["version"]);
        Assert.Null(resource["meta"]?["created"]);
        Assert.Null(resource["meta"]?["resourceType"]);
    }

    private static HttpRequestMessage ConditionalRequest(
        string method,
        string target,
        string header,
        string condition
    )
    {
        var request = new HttpRequestMessage(new HttpMethod(method), new Uri(target, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "cap-wire");
        request.Headers.TryAddWithoutValidation(header, condition);

        return request;
    }

    private static JsonObject ScopedUserDocument() => new()
    {
        ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, EnterpriseSchemaId),
        [EnterpriseSchemaId] = new JsonObject { ["costCenter"] = "private-cost" },
        ["userName"] = "visible-login",
        ["displayName"] = "private-name",
        ["name"] = new JsonObject
        {
            ["givenName"] = "private-given",
            ["familyName"] = "public-family",
        },
    };

    private static string InventoryFilter(
        string name
    ) => name switch
    {
        "csv-cost-center" => EnterpriseSchemaId + ":costCenter eq \"csv-source\"",
        "foreign-cost-center" => EnterpriseSchemaId + ":costCenter eq \"other-tenant\"",
        "has-extension" => "schemas eq " + JsonSerializer.Serialize(EnterpriseSchemaId),
        "lacks-extension" => "not (schemas eq " + JsonSerializer.Serialize(EnterpriseSchemaId) + ")",
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    /// <summary>Lets alice create the user with private fields and returns its id.</summary>
    private async Task<string> ArrangeScopedUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync("Users", "alice", ScopedUserDocument(), cancellationToken);
        created.EnsureSuccessStatusCode();

        return (string?)(await BodyAsync(created, cancellationToken))["id"]
            ?? throw new InvalidOperationException("The user has no id.");
    }

    /// <summary>Lets three inventories each create a user with the same login and their name as cost center.</summary>
    private async Task ArrangeSharedLoginsAsync(
        CancellationToken cancellationToken
    )
    {
        foreach (var actor in new[] { "alice", "csv-source", "other-tenant" })
        {
            using var created = await SendAsync(
                "Users",
                actor,
                new JsonObject
                {
                    ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, EnterpriseSchemaId),
                    ["userName"] = "shared-login",
                    [EnterpriseSchemaId] = new JsonObject { ["costCenter"] = actor },
                },
                cancellationToken);

            created.EnsureSuccessStatusCode();
        }
    }
}
