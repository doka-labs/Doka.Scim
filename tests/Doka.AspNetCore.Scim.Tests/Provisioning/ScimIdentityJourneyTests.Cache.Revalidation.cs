namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string CachedUserBody = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"local","displayName":"Visible",
        "externalId":"host-private"}
        """;

    [Fact]
    public async Task PostUser_HostPrivateFieldInTheResponse_ForbidsStoring()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", "cache", CachedUserBody, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(created.Headers.CacheControl, exactMatch: false)
                .NoStore);
    }

    [Fact]
    public async Task GetUser_WholeRepresentationWithHostPrivateField_ForbidsStoring()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateCachedUserAsync(cancellationToken);

        // Act
        using var whole = await ReadCachedAsync(HttpMethod.Get, path, null, "cache", false, cancellationToken);

        // Assert
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(whole.Headers.CacheControl, exactMatch: false)
                .NoStore);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task ReadUser_SecretFreeSelection_AllowsOnlyAPrivateRevalidatedCache(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var selected = await CreateCachedUserAsync(cancellationToken) + "?excludedAttributes=externalId";

        // Act
        using var response = await ReadCachedAsync(
            new HttpMethod(method),
            selected,
            null,
            "cache",
            false,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPrivateRevalidatedCache(response);
        Assert.True(method == "GET" || (await response.Content.ReadAsByteArrayAsync(cancellationToken)).Length == 0);
    }

    [Fact]
    public async Task GetUser_SecretFreeSelectionWithCurrentValidator_ReturnsNotModifiedWithTheSameCacheRules()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (selected, tag) = await CreateCachedSelectionAsync(cancellationToken);

        // Act
        using var revalidated = await ReadCachedAsync(HttpMethod.Get, selected, tag, "cache", false, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
        Assert.Equal(
            tag,
            Assert
                .IsType<EntityTagHeaderValue>(revalidated.Headers.ETag, exactMatch: false)
                .ToString());

        AssertPrivateRevalidatedCache(revalidated);
    }

    [Fact]
    public async Task GetUser_HostWithoutCachePolicy_ReturnsTheBodyWithNoStore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (selected, tag) = await CreateCachedSelectionAsync(cancellationToken);

        // Act
        using var defaultHost = await ReadCachedAsync(
            HttpMethod.Get,
            selected,
            tag,
            "source-a",
            false,
            cancellationToken);

        // Assert
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(defaultHost.Headers.CacheControl, exactMatch: false)
                .NoStore);

        Assert.Equal(HttpStatusCode.OK, defaultHost.StatusCode);
    }

    [Fact]
    public async Task GetUser_HostRequestsNoStore_ForbidsStoring()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (selected, _) = await CreateCachedSelectionAsync(cancellationToken);

        // Act
        using var strict = await ReadCachedAsync(HttpMethod.Get, selected, null, "cache", true, cancellationToken);

        // Assert
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(strict.Headers.CacheControl, exactMatch: false)
                .NoStore);
    }

    [Fact]
    public async Task GetUser_OtherSourceWithValidator_Returns404WithNoStore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (selected, tag) = await CreateCachedSelectionAsync(cancellationToken);

        // Act
        using var wrongSource = await ReadCachedAsync(
            HttpMethod.Get,
            selected,
            tag,
            "source-b",
            false,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, wrongSource.StatusCode);
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(wrongSource.Headers.CacheControl, exactMatch: false)
                .NoStore);
    }

    [Fact]
    public async Task GetUser_ChangedCacheRevision_ReturnsTheBodyInsteadOfNotModified()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (selected, tag) = await CreateCachedSelectionAsync(cancellationToken);
        App.Services.GetRequiredService<Access>()
            .CacheRevision = "2";

        // Act
        using var newContract = await ReadCachedAsync(HttpMethod.Get, selected, tag, "cache", false, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, newContract.StatusCode);
    }

    [Fact]
    public async Task GetUser_ReducedReadGrantUnderTheSameRevision_ReturnsTheReducedBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (selected, _) = await CreateCachedSelectionAsync(cancellationToken);
        var access = App.Services.GetRequiredService<Access>();
        access.CacheRevision = "2";
        using var newContract = await ReadCachedAsync(
            HttpMethod.Get,
            selected,
            null,
            "cache",
            false,
            cancellationToken);

        access.AllowDisplayName = false;

        // Act
        using var reduced = await ReadCachedAsync(
            HttpMethod.Get,
            selected,
            Assert
                .IsType<EntityTagHeaderValue>(newContract.Headers.ETag, exactMatch: false)
                .ToString(),
            "cache",
            false,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reduced.StatusCode);
        using var limited = await ReadAsync(reduced, cancellationToken);
        Assert.False(limited.RootElement.TryGetProperty("displayName", out _));
    }

    private async Task<string> CreateCachedUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", "cache", CachedUserBody, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);

        return "Users/"
            + body
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private async Task<(string Selected, string Tag)> CreateCachedSelectionAsync(
        CancellationToken cancellationToken
    )
    {
        var selected = await CreateCachedUserAsync(cancellationToken) + "?excludedAttributes=externalId";
        using var first = await ReadCachedAsync(HttpMethod.Get, selected, null, "cache", false, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, first.StatusCode);

        return (selected, Assert
            .IsType<EntityTagHeaderValue>(first.Headers.ETag, exactMatch: false)
            .ToString());
    }

    private async Task<HttpResponseMessage> ReadCachedAsync(
        HttpMethod method,
        string target,
        string? previous,
        string principal,
        bool hostNoStore,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", principal);
        request.Headers.Accept.ParseAdd("application/json");
        if (previous is not null)
        {
            request.Headers.IfNoneMatch.ParseAdd(previous);
        }

        if (hostNoStore)
        {
            request.Headers.Add("X-Test-Host-NoStore", "true");
        }

        return await Client.SendAsync(request, cancellationToken);
    }

    private static void AssertPrivateRevalidatedCache(
        HttpResponseMessage response
    )
    {
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(response.Headers.CacheControl, exactMatch: false)
                .Private);

        Assert.True(response.Headers.CacheControl.NoCache);
        Assert.True(response.Headers.CacheControl.NoTransform);
        Assert.Contains("Authorization", response.Headers.Vary);
        Assert.Contains("Cookie", response.Headers.Vary);
        Assert.Contains("X-Test-Grant", response.Headers.Vary);
        Assert.Contains("Accept", response.Headers.Vary);
        Assert.Contains("Accept-Encoding", response.Headers.Vary);
    }
}
