using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimSearchCursorRightsTests
{
    private const string FirstPage = "/Users?cursor=&count=2&sortBy=userName";
    private const string NextPage = "/Users?count=2&sortBy=userName&cursor=";

    [Fact]
    public async Task GetUsers_CountOnlyCursorRequestWithMatches_ReturnsTheTotalAndANextCursorThatKeepsTheStart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var first = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?cursor=&count=0",
            HttpStatusCode.OK,
            cancellationToken);

        var next = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?count=0&cursor=" + Cursor(first),
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        foreach (var page in new[] { first, next })
        {
            Assert.Equal(
                3,
                page
                    .GetProperty("totalResults")
                    .GetInt32());

            Assert.Empty(
                page
                    .GetProperty("Resources")
                    .EnumerateArray());

            Assert.False(string.IsNullOrEmpty(Cursor(page)));
        }
    }

    [Fact]
    public async Task GetUsers_CountOnlyCursorRequestWithoutMatches_ReturnsNoNextCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var page = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?cursor=&count=0&filter=userName%20eq%20%22nobody%22",
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal(
            0,
            page
                .GetProperty("totalResults")
                .GetInt32());

        Assert.False(page.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task GetUsers_RetainedCursorAfterRightsAreNarrowed_ReturnsTheNextPageUnderTheCurrentRights()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = RetainingGrant(null, "rights-1") };
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        var visible = await IdsAsync(host, cancellationToken);
        policy.SearchGrant = RetainingGrant([visible["bob"], visible["carol"]], "rights-2");
        policy.CanReadField = (_, path) => path != "displayName";

        // Act
        var (status, next) = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            2,
            next
                .GetProperty("totalResults")
                .GetInt32());

        var carol = Assert.Single(
            next
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "carol",
            carol
                .GetProperty("userName")
                .GetString());

        Assert.False(carol.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task GetUsers_CursorWithoutRetentionAfterRightsAreNarrowed_ReturnsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = new ScimSearchGrant(null, "rights-1") };
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        var visible = await IdsAsync(host, cancellationToken);
        policy.SearchGrant = new ScimSearchGrant([visible["bob"], visible["carol"]], "rights-2");

        // Act
        var answer = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        AssertInvalidCursor(answer);
    }

    [Fact]
    public async Task GetUsers_HostAcceptsThePriorPolicyRevision_ContinuesTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = new ScimSearchGrant(null, "rights-1") };
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        policy.SearchGrant = new ScimSearchGrant(null, "rights-2")
        {
            CanContinuePriorRevision = prior => prior == "rights-1",
        };

        // Act
        var (status, next) = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Single(
            next
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Fact]
    public async Task GetUsers_HostAcceptsOnlyAnotherPriorPolicyRevision_ReturnsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = new ScimSearchGrant(null, "rights-1") };
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        policy.SearchGrant = new ScimSearchGrant(null, "rights-3")
        {
            CanContinuePriorRevision = prior => prior == "rights-2",
        };

        // Act
        var answer = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        AssertInvalidCursor(answer);
    }

    [Fact]
    public async Task GetUsers_CursorWithoutSearchGrantAfterAFieldReadRightIsWithdrawn_ReturnsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        policy.CanReadField = (_, path) => path != "displayName";

        // Act
        var answer = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        AssertInvalidCursor(answer);
    }

    [Fact]
    public async Task GetUsers_CursorOfAnotherReadableEmailType_ReturnsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ExtraChannels = catalog => [EmailReader(catalog, "work"), EmailReader(catalog, "home")],
        };

        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        policy.ChannelOf = _ => "work";
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        policy.ChannelOf = _ => "home";

        // Act
        var answer = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        AssertInvalidCursor(answer);
    }

    [Fact]
    public async Task GetUsers_CursorWithoutSearchGrantUnderUnchangedReadRights_ContinuesTheWalk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        policy.CanReadField = (_, path) => path != "displayName";
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        policy.CanReadField = (_, path) => path is not "displayName";

        // Act
        var (status, next) = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        var carol = Assert.Single(
            next
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "carol",
            carol
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData("rights-1", HttpStatusCode.OK)]
    [InlineData("rights-0", HttpStatusCode.BadRequest)]
    public async Task GetUsers_NewPolicyRevisionWithAHostProof_ContinuesOnlyTheProvenRevision(
        string proven,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = new ScimSearchGrant(null, "rights-1") };
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        policy.SearchGrant = new ScimSearchGrant(null, "rights-2")
        {
            CanContinuePriorRevision = revision => revision == proven,
        };

        // Act
        var (status, _) = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task GetUsers_HostProofAfterObjectRightsAreNarrowed_WithholdsTheRevokedUsers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = new ScimSearchGrant(null, "rights-1") };
        await using var host = await StartWithUsersAsync(policy, cancellationToken);
        var first = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        var visible = await IdsAsync(host, cancellationToken);
        policy.SearchGrant = new ScimSearchGrant([visible["bob"]], "rights-2")
        {
            CanContinuePriorRevision = _ => true,
        };

        // Act
        var (status, next) = await host.AnswerAsync(HttpMethod.Get, NextPage + Cursor(first), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            1,
            next
                .GetProperty("totalResults")
                .GetInt32());

        Assert.DoesNotContain("carol", next.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>Gets a channel that reads every field, but only the emails of one type.</summary>
    private static ScimChannel EmailReader(
        ScimResourceCatalog catalog,
        string type
    ) => new(
        type,
        ScimChannelKind.Scim,
        ScimChannelOperations.Read,
        [],
        catalog
            .ResourceTypes
            .Select(resource => new ScimChannelResourceGrant(
                resource.Name,
                ScimTestChannels
                    .Except(resource, path => path == "emails", _ => true)
                    .Read
                    .Concat(
                        resource.Name == "User"
                            ? [$"emails[type eq \"{type}\"]"]
                            : [])))
            .ToList())
    {
        TenantId = ScimProviderTestPolicy.TenantId,
    };

    private static ScimSearchGrant RetainingGrant(
        IReadOnlyCollection<string>? allowedIds,
        string revision
    ) => new(allowedIds, revision, new ScimSearchOptions { RequireCursorTotal = true })
    {
        RetainAfterAuthorizationChange = true,
    };

    private static void AssertInvalidCursor(
        (HttpStatusCode Status, JsonElement Body) answer
    ) => Assert.Equal(
        (HttpStatusCode.BadRequest, "invalidCursor", false),
        (answer.Status, answer
            .Body
            .GetProperty("scimType")
            .GetString(), answer.Body.TryGetProperty("Resources", out _)));

    private static string Cursor(
        JsonElement page
    ) => Uri.EscapeDataString(
        page
            .GetProperty("nextCursor")
            .GetString()
        ?? string.Empty);

    private static async Task<Dictionary<string, string>> IdsAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => (await host.ReadAsync(HttpMethod.Get, "/Users?count=10", HttpStatusCode.OK, cancellationToken))
        .GetProperty("Resources")
        .EnumerateArray()
        .ToDictionary(
            user => user
                    .GetProperty("userName")
                    .GetString()
                ?? string.Empty,
            user => user
                    .GetProperty("id")
                    .GetString()
                ?? string.Empty,
            StringComparer.Ordinal);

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
}
