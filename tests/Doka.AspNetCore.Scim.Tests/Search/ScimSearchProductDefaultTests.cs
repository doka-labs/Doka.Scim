using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>Searches of a host that leaves every search option untouched.</summary>
public sealed class ScimSearchProductDefaultTests
{
    private const string Request = """{"count":1,"sortBy":"userName"}""";

    private static readonly ScimResourceTypeDefinition s_badge = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [new ScimAttributeDefinition("label", ScimAttributeType.Text)]));

    [Fact]
    public async Task ServiceProviderConfig_UntouchedSearchOptions_PublishesTheProductDefaults()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new TestClock(), cancellationToken);

        // Act
        var (_, configuration) = await host.AnswerAsync(HttpMethod.Get, "/ServiceProviderConfig", cancellationToken);

        // Assert
        var pagination = configuration.GetProperty("pagination");
        Assert.Equal(
            (100, 1000, 900),
            (pagination
                .GetProperty("defaultPageSize")
                .GetInt32(), pagination
                .GetProperty("maxPageSize")
                .GetInt32(), pagination
                .GetProperty("cursorTimeout")
                .GetInt32()));
    }

    [Theory]
    [InlineData("""{"cursor":""}""")]
    [InlineData("""{"startIndex":1}""")]
    public async Task Search_MoreMatchesThanTheDefaultWithoutCount_ReturnsOneHundred(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new TestClock(), cancellationToken, Users(101));

        // Act
        var get = await ScimCursorRequests.SearchAsync(
            host,
            false,
            ScimCursorRequests.Json(request),
            cancellationToken);

        var post = await ScimCursorRequests.SearchAsync(
            host,
            true,
            ScimCursorRequests.Json(request),
            cancellationToken);

        // Assert
        foreach (var (_, page) in new[] { get, post })
        {
            Assert.Equal(
                100,
                ScimCursorRequests.Values(page)
                    .Length);

            Assert.Equal(101, ScimCursorRequests.Total(page));
        }
    }

    [Fact]
    public async Task Search_CursorBeforeTheDefaultLifetimeEnds_Continues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new TestClock();
        await using var host = await StartAsync(clock, cancellationToken, Users(2));
        var first = await PageAsync(host, null, cancellationToken);
        clock.Now += TimeSpan.FromSeconds(899);

        // Act
        var (status, _) = await ContinueAsync(host, first, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
    }

    [Fact]
    public async Task Search_CursorAfterTheDefaultLifetime_Returns400ExpiredCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new TestClock();
        await using var host = await StartAsync(clock, cancellationToken, Users(2));
        var first = await PageAsync(host, null, cancellationToken);
        clock.Now += TimeSpan.FromSeconds(900);

        // Act
        var answer = await ContinueAsync(host, first, cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "expiredCursor");
    }

    [Fact]
    public async Task Search_WalkLongerThanOneLifetime_ContinuesWithTheNewCursorOfEachPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new TestClock();
        await using var host = await StartAsync(clock, cancellationToken, Users(4));
        var page = await PageAsync(host, null, cancellationToken);
        for (var step = 0; step < 2; step++)
        {
            clock.Now += TimeSpan.FromMinutes(10);
            page = await PageAsync(host, ScimCursorRequests.Next(page), cancellationToken);
        }

        clock.Now += TimeSpan.FromMinutes(10);

        // Act
        var (status, last) = await ContinueAsync(host, page, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["user003"], ScimCursorRequests.Values(last));
    }

    [Theory]
    [InlineData("/Users", false)]
    [InlineData("/Users", true)]
    [InlineData("/Badges", false)]
    [InlineData("/Badges", true)]
    [InlineData("", false)]
    [InlineData("", true)]
    public async Task Search_WithoutSortBy_ReturnsAscendingIds(
        string path,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new TestClock(), cancellationToken, Users(6));
        await CreateBadgesAsync(host, 6, cancellationToken);

        // Act
        var (status, page) = await ScimCursorRequests.SearchAsync(
            host,
            post,
            ScimCursorRequests.Json("""{"count":20}"""),
            cancellationToken,
            path);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        var ids = ScimCursorRequests.Values(page, "id");
        Assert.Equal(
            path.Length == 0
                ? 12
                : 6,
            ids.Length);

        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
    }

    [Fact]
    public async Task Search_CustomTypeWithMoreMatchesThanTheDefault_ReturnsOneHundred()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new TestClock(), cancellationToken);
        await CreateBadgesAsync(host, 101, cancellationToken);

        // Act
        var (_, page) = await host.AnswerAsync(HttpMethod.Get, "/Badges", cancellationToken);

        // Assert
        Assert.Equal(
            100,
            ScimCursorRequests.Values(page, "id")
                .Length);
    }

    [Fact]
    public void PageByteTarget_UntouchedOptions_IsTenMebibytes() => Assert.Equal(
        10_485_760,
        new ScimSearchOptions().PageByteTarget);

    [Theory]
    [InlineData("/Users", 1, 1)]
    [InlineData("/Badges", 1, 1)]
    [InlineData("", 1, 1)]
    [InlineData("/Users", null, 3)]
    [InlineData("/Badges", null, 3)]
    [InlineData("", null, 6)]
    public async Task Search_PageByteTarget_LimitsThePageOnlyWhenItIsSet(
        string path,
        int? target,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new TestClock(),
            cancellationToken,
            Users(3),
            new ScimSearchOptions { PageByteTarget = target });

        await CreateBadgesAsync(host, 3, cancellationToken);

        // Act
        var (status, page) = await host.AnswerAsync(HttpMethod.Get, path + "?count=20", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            expected,
            ScimCursorRequests.Values(page, "id")
                .Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Search_PageByteTargetBelowOne_Returns503(
        int target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new TestClock(),
            cancellationToken,
            Users(1),
            new ScimSearchOptions { PageByteTarget = target });

        // Act
        var answer = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.ServiceUnavailable, null);
    }

    [Fact]
    public async Task Search_GroupAboveThePageByteTarget_ReturnsEveryMemberAndACursorToTheNextGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new TestClock(),
            cancellationToken,
            options: new ScimSearchOptions { PageByteTarget = 256 });

        var members = new List<string>();
        foreach (var user in Users(20))
        {
            var created = await host.CreateUserAsync(user, cancellationToken);
            members.Add(ScimCursorRequests.Text(created, "id") ?? "");
        }

        await CreateGroupAsync(host, "first", members, cancellationToken);
        await CreateGroupAsync(host, "second", [], cancellationToken);

        // Act
        var first = await ScimCursorRequests.PageAsync(
            host,
            false,
            ScimCursorRequests.Json("""{"count":2,"sortBy":"displayName"}"""),
            cancellationToken,
            "/Groups");

        var second = await ScimCursorRequests.PageAsync(
            host,
            false,
            ScimCursorRequests.With(
                ScimCursorRequests.Json("""{"count":2,"sortBy":"displayName"}"""),
                ScimCursorRequests.Next(first)),
            cancellationToken,
            "/Groups");

        // Assert
        Assert.Equal(["first"], ScimCursorRequests.Values(first, "displayName"));
        Assert.Equal(
            members.Order(StringComparer.Ordinal),
            first
                .GetProperty("Resources")[0]
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => ScimCursorRequests.Text(member, "value"))
                .Order(StringComparer.Ordinal));

        Assert.Equal(["second"], ScimCursorRequests.Values(second, "displayName"));
    }

    private static async Task CreateGroupAsync(
        ScimProviderTestHost host,
        string name,
        List<string> members,
        CancellationToken cancellationToken
    )
    {
        var group = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:Group"),
            ["displayName"] = name,
            ["members"] = new JsonArray(
                members
                    .Select(id => (JsonNode)new JsonObject { ["value"] = id })
                    .ToArray()),
        };

        await host.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            group.ToJsonString());
    }

    private static async Task CreateBadgesAsync(
        ScimProviderTestHost host,
        int count,
        CancellationToken cancellationToken
    )
    {
        for (var index = 0; index < count; index++)
        {
            await host.ReadAsync(
                HttpMethod.Post,
                "/Badges",
                HttpStatusCode.Created,
                cancellationToken,
                """{"schemas":["urn:example:badge"],"label":"badge"}""");
        }
    }

    private static string[] Users(
        int count
    ) => Enumerable
        .Range(0, count)
        .Select(index => "user" + index.ToString("D3", CultureInfo.InvariantCulture))
        .ToArray();

    private static Task<JsonElement> PageAsync(
        ScimProviderTestHost host,
        string? cursor,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.PageAsync(
        host,
        false,
        ScimCursorRequests.With(ScimCursorRequests.Json(Request), cursor),
        cancellationToken);

    private static Task<(HttpStatusCode Status, JsonElement Body)> ContinueAsync(
        ScimProviderTestHost host,
        JsonElement page,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.SearchAsync(
        host,
        false,
        ScimCursorRequests.With(ScimCursorRequests.Json(Request), ScimCursorRequests.Next(page)),
        cancellationToken);

    private static Task<ScimProviderTestHost> StartAsync(
        TestClock clock,
        CancellationToken cancellationToken,
        string[]? users = null,
        ScimSearchOptions? options = null
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = ScimCursorRequests.Capabilities,
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_badge],
            ConfigureServices = services => services.AddSingleton<TimeProvider>(clock),
        };

        policy.ProvisionedTypes.Add("Badge");
        if (options is not null)
        {
            policy.SearchGrant = new ScimSearchGrant(null, "options", options);
        }

        return ScimCursorRequests.StartAsync(policy, cancellationToken, users ?? []);
    }

    private sealed class TestClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(
            2026,
            12,
            1,
            9,
            0,
            0,
            TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
