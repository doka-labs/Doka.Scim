using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Search;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimSearchWithoutGrantTests
{
    private const string SearchRequest = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"filter":"userName eq \"bob\""}
        """;

    [Fact]
    public async Task GetUsers_FilterWithoutSearchGrant_ReturnsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22bob%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(
            1,
            list
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(["bob"], UserNames(list));
    }

    [Fact]
    public async Task GetUsers_ListWithoutSearchGrant_ReturnsTheFullInventory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(
            3,
            list
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            ["alice", "bob", "carol"],
            UserNames(list)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GetUsers_SortWithoutSearchGrant_OrdersTheInventory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?sortBy=userName&sortOrder=descending&startIndex=1",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["carol", "bob", "alice"], UserNames(list));
    }

    [Fact]
    public async Task PostCollectionSearch_WithoutSearchGrant_ReturnsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search",
            cancellationToken,
            SearchRequest);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["bob"], UserNames(list));
    }

    [Fact]
    public async Task PostRootSearch_WithoutSearchGrant_ReturnsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group],
        };

        await using var host = await StartWithUsersAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Post, "/.search", cancellationToken, SearchRequest);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["bob"], UserNames(list));
    }

    [Fact]
    public async Task GetUsers_SearchOperationNotAuthorized_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        policy.DeniedOperations.Add(ScimProvisioningOperation.Search);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, errorStatus);
        Assert.Equal(
            "404",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("Resources", out _));
    }

    [Fact]
    public async Task GetUsers_IdentityFieldNotReadableWithoutSearchGrant_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        policy.CanReadField = (_, path) => path != "id";

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, errorStatus);
        Assert.Equal(
            "404",
            error
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetUsers_FieldNotReadableWithoutSearchGrant_OmitsTheField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        policy.CanReadField = (_, path) => path != "displayName";

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        var resources = list
            .GetProperty("Resources")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(3, resources.Length);
        Assert.All(
            resources,
            resource =>
            {
                Assert.False(resource.TryGetProperty("displayName", out _));
                Assert.True(resource.TryGetProperty("userName", out _));
            });
    }

    [Fact]
    public async Task GetUsers_FilterOnFieldNotReadableWithoutSearchGrant_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        policy.CanReadField = (_, path) => path != "displayName";

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=displayName%20eq%20%22Bob%20Example%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, errorStatus);
        Assert.Equal(
            "403",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("Resources", out _));
    }

    [Fact]
    public async Task GetUsers_ExplicitGrantRestrictsObjects_ReturnsOnlyTheGrantedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.CreateUserAsync("alice", cancellationToken);
        var created = await host.CreateUserAsync("bob", cancellationToken);
        var bob = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        policy.SearchGrant = new ScimSearchGrant([bob], "host-revision-1");

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(
            1,
            list
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(["bob"], UserNames(list));
    }

    [Fact]
    public async Task GetUsers_ExplicitGrantDisablesFilter_RejectsTheFilter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            SearchGrant = new ScimSearchGrant(
                null,
                "host-revision-1",
                new ScimSearchOptions { AllowFilter = false }),
        };

        await using var host = await StartWithUsersAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22bob%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
    }

    [Fact]
    public async Task GetUsers_CursorIssuedWithoutSearchGrant_ContinuesOnTheNextRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(new ScimProviderTestPolicy(), cancellationToken);
        var first = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?cursor=&count=2&sortBy=userName",
            HttpStatusCode.OK,
            cancellationToken);

        var cursor = Uri.EscapeDataString(
            Assert.IsType<string>(
                first
                    .GetProperty("nextCursor")
                    .GetString(),
                exactMatch: false));

        // Act
        var (secondStatus, second) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=2&sortBy=userName&cursor=" + cursor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, secondStatus);
        Assert.Equal(["alice", "bob"], UserNames(first));
        Assert.Equal(["carol"], UserNames(second));
    }

    [Fact]
    public async Task GetUsers_CursorIssuedWithoutSearchGrantAfterHostSuppliesAGrant_RejectsTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?cursor=&count=2&sortBy=userName",
            HttpStatusCode.OK,
            cancellationToken);

        var cursor = Uri.EscapeDataString(
            Assert.IsType<string>(
                first
                    .GetProperty("nextCursor")
                    .GetString(),
                exactMatch: false));

        policy.SearchGrant = new ScimSearchGrant(null, "host-revision-1");

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=2&sortBy=userName&cursor=" + cursor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        Assert.Equal(
            "invalidCursor",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.False(error.TryGetProperty("Resources", out _));
    }

    [Fact]
    public async Task GetUsers_SearchBudgetExhaustedWithoutSearchGrant_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            SearchRate = new ScimSearchRateOptions
            {
                Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1)),
            },
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        using var admitted = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Act
        using var limited = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, admitted.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task InspectAsync_ResolverSuppliesNoSearchGrant_ReportsCollectionSearchAsActive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "test"));
        var catalog = new ScimResourceCatalog([ScimIdentityResourceTypes.User]);

        // Act
        var diagnostics = await ScimSearchHosting.InspectAsync(host.Services, principal, catalog, cancellationToken);

        // Assert
        var collection = Assert.Single(diagnostics, row => row.Feature == "search.collection.User");
        Assert.Equal(ScimFeatureState.Active, collection.State);
    }

    [Fact]
    public async Task GetServiceProviderConfig_HostPassesNoCatalogAndNoSearchGrant_PublishesTheEffectiveSearchSupport()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities(
                [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer token.")],
                filter: true,
                sort: true),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.True(
            configuration
                .GetProperty("filter")
                .GetProperty("supported")
                .GetBoolean());

        Assert.Equal(
            1000,
            configuration
                .GetProperty("filter")
                .GetProperty("maxResults")
                .GetInt32());

        Assert.True(
            configuration
                .GetProperty("sort")
                .GetProperty("supported")
                .GetBoolean());

        Assert.True(
            configuration
                .GetProperty("pagination")
                .GetProperty("cursor")
                .GetBoolean());

        Assert.True(
            configuration
                .GetProperty("pagination")
                .GetProperty("index")
                .GetBoolean());
    }

    private static async Task<ScimProviderTestHost> StartWithUsersAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.CreateUserAsync("alice", cancellationToken, ""","displayName":"Alice Example" """);
        await host.CreateUserAsync("bob", cancellationToken, ""","displayName":"Bob Example" """);
        await host.CreateUserAsync("carol", cancellationToken, ""","displayName":"Carol Example" """);

        return host;
    }

    private static string[] UserNames(
        JsonElement list
    ) => list
        .GetProperty("Resources")
        .EnumerateArray()
        .Select(resource => Assert.IsType<string>(
            resource
                .GetProperty("userName")
                .GetString(),
            exactMatch: false))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
