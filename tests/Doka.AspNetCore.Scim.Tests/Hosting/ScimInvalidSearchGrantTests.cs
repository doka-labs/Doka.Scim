namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimInvalidSearchGrantTests
{
    private const int InvalidSearchGrantEvent = 4014;

    private const string SearchRequest = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"]}""";

    private static readonly Dictionary<string, ScimSearchOptions> s_invalidOptions = new(StringComparer.Ordinal)
    {
        ["page size of zero"] = new ScimSearchOptions { DefaultPageSize = 0 },
        ["maximum below the default page size"] = new ScimSearchOptions
        {
            DefaultPageSize = 10,
            MaximumPageSize = 5,
        },
        ["no pagination method"] = new ScimSearchOptions
        {
            AllowCursor = false,
            AllowOffset = false,
        },
        ["undefined default method"] = new ScimSearchOptions { DefaultMethod = (ScimPaginationMethod)99 },
        ["default method that is not allowed"] = new ScimSearchOptions
        {
            AllowCursor = false,
            DefaultMethod = ScimPaginationMethod.Cursor,
        },
        ["unparsable default sort path"] = new ScimSearchOptions { DefaultSortBy = "[" },
    };

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> InvalidOptions => new(s_invalidOptions.Keys);

    [Theory]
    [InlineData("GET", "/Users")]
    [InlineData("GET", "/Groups")]
    [InlineData("POST", "/Users/.search")]
    [InlineData("GET", "/")]
    [InlineData("POST", "/.search")]
    public async Task Search_HostGrantCarriesOptionsOutsideTheirRanges_Returns503WithScimErrorThatRevealsNoOption(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            SearchGrant = new ScimSearchGrant(null, "revision-1", s_invalidOptions["page size of zero"]),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            method == "POST"
                ? SearchRequest
                : null);

        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "The configured search operation is unavailable.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    [Fact]
    public async Task GetServiceProviderConfig_HostGrantCarriesOptionsOutsideTheirRanges_Returns503WithScimError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities(
                [new ScimAuthenticationScheme("oauthbearertoken", "OAuth bearer token", "A token for this test.")]),
            SearchGrant = new ScimSearchGrant(null, "revision-1", s_invalidOptions["page size of zero"]),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/ServiceProviderConfig", cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        using var error = JsonDocument.Parse(body);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public async Task GetUsers_HostGrantCarriesOptionsOutsideTheirRanges_Returns503(
        string options
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            SearchGrant = new ScimSearchGrant(null, "revision-1", s_invalidOptions[options]),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetServiceProviderConfig_HostGrantCarriesOptionsOutsideTheirRanges_LogsUnderTheSearchCategory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities(
                [new ScimAuthenticationScheme("oauthbearertoken", "OAuth bearer token", "A token for this test.")]),
            SearchGrant = new ScimSearchGrant(null, "revision-1", s_invalidOptions["page size of zero"]),
            Log = log,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/ServiceProviderConfig", cancellationToken);

        // Assert
        var entry = Assert.Single(log.Entries, entry => entry.EventId == InvalidSearchGrantEvent);
        Assert.Equal(
            (LogLevel.Error, "Doka.AspNetCore.Scim.Search.ScimSearchGrantOptions"),
            (entry.Level, entry.Category));
    }

    [Fact]
    public async Task GetUsers_HostGrantCarriesOptionsOutsideTheirRanges_LogsOneErrorNamingTheResourceType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            SearchGrant = new ScimSearchGrant(null, "revision-1", s_invalidOptions["page size of zero"]),
            Log = log,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        var entry = Assert.Single(log.Entries, entry => entry.EventId == InvalidSearchGrantEvent);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("Doka.AspNetCore.Scim.Search.ScimSearchGrantOptions", entry.Category);
        Assert.Contains("resource type User", entry.Message, StringComparison.Ordinal);
        Assert.Contains("ScimSearchHosting.InspectAsync", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetUsers_HostGrantCarriesOptionsInsideTheirRanges_Returns200WithoutLoggingTheGrant()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            SearchGrant = new ScimSearchGrant(null, "revision-1", new ScimSearchOptions { DefaultPageSize = 1 }),
            Log = log,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == InvalidSearchGrantEvent);
    }
}
