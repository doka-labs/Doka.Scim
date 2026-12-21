namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string ETagRoot = "/features/";
    private const string ETagActor = "source-a";

    private const string SecondUserName = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"second"}""";

    [Fact]
    public async Task GetServiceProviderConfig_EmptyMountedCatalog_ReportsEtagUnsupported()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseETagCapability();

        // Act
        using var config = await SendAsync(
            HttpMethod.Get,
            "/empty-resource-catalog/ServiceProviderConfig",
            ETagActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        using var metadata = await ReadAsync(config, cancellationToken);
        Assert.False(
            metadata
                .RootElement
                .GetProperty("etag")
                .GetProperty("supported")
                .GetBoolean());
    }

    [Fact]
    public async Task GetUser_EmptyMountedCatalog_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseETagCapability();

        // Act
        using var missing = await SendAsync(
            HttpMethod.Get,
            "/empty-resource-catalog/Users/example",
            ETagActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task GetServiceProviderConfig_MountedUserCatalog_ReportsEtagSupported()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseETagCapability();

        // Act
        using var config = await SendAsync(
            HttpMethod.Get,
            ETagRoot + "ServiceProviderConfig",
            ETagActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        using var metadata = await ReadAsync(config, cancellationToken);
        Assert.True(
            metadata
                .RootElement
                .GetProperty("etag")
                .GetProperty("supported")
                .GetBoolean());
    }

    [Fact]
    public async Task GetUser_MountedUserCatalog_ReturnsAStrongETagMatchingMetaVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseETagCapability();
        var path = await CreateETagUserAsync(cancellationToken);

        // Act
        using var get = await SendAsync(HttpMethod.Get, path, ETagActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var tag = Assert.IsType<EntityTagHeaderValue>(get.Headers.ETag);
        Assert.False(tag.IsWeak);
        using var original = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            tag.ToString(),
            original
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Fact]
    public async Task GetServiceProviderConfig_EtagSupportedFieldWithoutGrant_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseETagCapability();
        App.Services.GetRequiredService<Access>()
            .HiddenDiscoveryField = "etag.supported";

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Get,
            ETagRoot + "ServiceProviderConfig",
            ETagActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task GetUser_CurrentETagWhileTheDiscoveryFieldIsHidden_Returns304()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, tag) = await CreateETagUserWithHiddenDiscoveryAsync(cancellationToken);

        // Act
        using var cached = await SendConditionalAsync(
            HttpMethod.Get,
            path,
            ETagActor,
            null,
            null,
            tag,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, cached.StatusCode);
    }

    [Fact]
    public async Task PutUser_CurrentETagWhileTheDiscoveryFieldIsHidden_ReplacesTheUserUnderANewETag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, tag) = await CreateETagUserWithHiddenDiscoveryAsync(cancellationToken);

        // Act
        using var update = await SendConditionalAsync(
            HttpMethod.Put,
            path,
            ETagActor,
            SecondUserName,
            tag,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var stored = await SendAsync(HttpMethod.Get, path, ETagActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        using var latest = await ReadAsync(stored, cancellationToken);
        Assert.NotEqual(tag, stored.Headers.ETag);
        Assert.Equal(
            "second",
            latest
                .RootElement
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task DeleteUser_ETagReplacedByAnUpdate_Returns412()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, tag) = await CreateETagUserWithHiddenDiscoveryAsync(cancellationToken);
        using var update = await SendConditionalAsync(
            HttpMethod.Put,
            path,
            ETagActor,
            SecondUserName,
            tag,
            null,
            cancellationToken);

        // Act
        using var stale = await SendConditionalAsync(
            HttpMethod.Delete,
            path,
            ETagActor,
            null,
            tag,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    private void UseETagCapability() => App.Services.GetRequiredService<Access>()
        .Capabilities = new ScimServiceCapabilities(
        [new ScimAuthenticationScheme("test", "Test", "Test authentication.")],
        etag: true);

    private async Task<string> CreateETagUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var create = await SendAsync(
            HttpMethod.Post,
            ETagRoot + "Users",
            ETagActor,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, create.StatusCode);
        using var body = await ReadAsync(create, cancellationToken);

        return ETagRoot
            + "Users/"
            + body
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private async Task<(string Path, EntityTagHeaderValue Tag)> CreateETagUserWithHiddenDiscoveryAsync(
        CancellationToken cancellationToken
    )
    {
        UseETagCapability();
        var path = await CreateETagUserAsync(cancellationToken);
        using var get = await SendAsync(HttpMethod.Get, path, ETagActor, cancellationToken);
        var tag = Assert.IsType<EntityTagHeaderValue>(get.Headers.ETag, exactMatch: false);
        App.Services.GetRequiredService<Access>()
            .HiddenDiscoveryField = "etag.supported";

        return (path, tag);
    }
}
