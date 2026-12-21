using Doka.Scim.Discovery;

namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    [Theory]
    [InlineData(
        "links",
        "https://trusted.example/scim/v2/help?a=1#read",
        "http://standards.example/spec",
        "https://docs.example/usage")]
    [InlineData("links-one", null, "http://standards.example/spec", null)]
    public async Task GetConfiguration_HelpUrlGrants_PublishesOnlyGrantedUrlsUnderTheTrustedServiceRoot(
        string grant,
        string? docs,
        string? spec,
        string? usage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ServiceProviderConfig", grant, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var config = body.RootElement;
        var scheme = Assert.Single(
            config
                .GetProperty("authenticationSchemes")
                .EnumerateArray());

        Assert.Equal(docs, OptionalText(config, "documentationUri"));
        Assert.Equal(spec, OptionalText(scheme, "specUri"));
        Assert.Equal(usage, OptionalText(scheme, "documentationUri"));
    }

    [Theory]
    [InlineData("pagination", null, false, true)]
    [InlineData("pagination.cursor", null, false, true)]
    [InlineData("pagination.index", null, false, true)]
    [InlineData("pagination.defaultPageSize", true, false, true)]
    [InlineData("meta.location", true, true, false)]
    public async Task GetConfiguration_OptionalFieldDenied_ProjectsTheRemainingFieldsInTheirContext(
        string denied,
        bool? cursor,
        bool defaultSize,
        bool location
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var get = await GetAsync("ServiceProviderConfig", "deny:" + denied, cancellationToken);
        using var body = await BodyAsync(get, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var root = body.RootElement;
        var pagination = root.TryGetProperty("pagination", out var details);
        Assert.Equal(
            cursor,
            pagination
                ? OptionalBoolean(details, "cursor")
                : null);

        Assert.Equal(defaultSize, pagination && details.TryGetProperty("defaultPageSize", out _));
        Assert.Equal(
            location,
            root
                .GetProperty("meta")
                .TryGetProperty("location", out _));

        Assert.Equal(location, get.Content.Headers.ContentLocation is not null);
    }

    [Theory]
    [InlineData("pagination")]
    [InlineData("pagination.cursor")]
    [InlineData("pagination.index")]
    [InlineData("pagination.defaultPageSize")]
    [InlineData("meta.location")]
    public async Task HeadConfiguration_OptionalFieldDenied_ReturnsTheValidatorsOfGetWithoutBody(
        string denied
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var get = await GetAsync("ServiceProviderConfig", "deny:" + denied, cancellationToken);

        // Act
        using var head = await SendAsync(HttpMethod.Head, "ServiceProviderConfig", "deny:" + denied, cancellationToken);
        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(get.Content.Headers.ContentLocation, head.Content.Headers.ContentLocation);
        Assert.Equal(get.Headers.ETag, head.Headers.ETag);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("pagination")]
    [InlineData("pagination.cursor")]
    [InlineData("pagination.index")]
    [InlineData("pagination.defaultPageSize")]
    [InlineData("meta.location")]
    public async Task GetConfiguration_OptionalFieldDeniedWithIfNoneMatchAny_Returns304WithTheValidatorsOfGet(
        string denied
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var get = await GetAsync("ServiceProviderConfig", "deny:" + denied, cancellationToken);

        // Act
        using var unchanged = await SendConditionalAsync(
            HttpMethod.Get,
            "ServiceProviderConfig",
            "deny:" + denied,
            "*",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(get.Content.Headers.ContentLocation, unchanged.Content.Headers.ContentLocation);
        Assert.Equal(get.Headers.ETag, unchanged.Headers.ETag);
    }

    [Fact]
    public async Task GetConfiguration_EventUrisDenied_KeepsTheAuthorizedAsynchronousCapability()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(
            "ServiceProviderConfig",
            "deny:securityEvents.eventUris",
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = body.RootElement.GetProperty("securityEvents");
        Assert.Equal("request", Text(events, "asyncRequest"));
        Assert.False(events.TryGetProperty("eventUris", out _));
    }

    [Theory]
    [InlineData("enhanced", true)]
    [InlineData("deny:authenticationSchemes.primary", null)]
    public async Task GetConfiguration_PreferredAuthenticationFlag_IsPublishedOnlyWithItsOwnFieldGrant(
        string grant,
        bool? primary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ServiceProviderConfig", grant, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var scheme = Assert.Single(
            body
                .RootElement
                .GetProperty("authenticationSchemes")
                .EnumerateArray());

        Assert.Equal("oauthbearertoken", Text(scheme, "type"));
        Assert.Equal(primary, OptionalBoolean(scheme, "primary"));
    }

    [Theory]
    [InlineData("ftp://example.org/help", "documentation")]
    [InlineData("urn:example:help", "documentation")]
    [InlineData("help with space", "documentation")]
    [InlineData("ftp://example.org/help", "schemeSpecification")]
    [InlineData("urn:example:help", "schemeSpecification")]
    [InlineData("help with space", "schemeSpecification")]
    [InlineData("ftp://example.org/help", "schemeDocumentation")]
    [InlineData("urn:example:help", "schemeDocumentation")]
    [InlineData("help with space", "schemeDocumentation")]
    public void CreateServiceCapabilities_HelpUrlIsNotAnHttpUrl_ThrowsArgumentException(
        string text,
        string position
    )
    {
        // Arrange
        var url = new Uri(text, UriKind.RelativeOrAbsolute);
        ScimAuthenticationScheme scheme = new("test", "Test", "Documentation");

        // Act
        var failure = Record.Exception(() => position switch
        {
            "documentation" => new ScimServiceCapabilities([scheme], documentation: url),
            "schemeSpecification" => new ScimServiceCapabilities([scheme with { Specification = url }]),
            _ => new ScimServiceCapabilities([scheme with { Documentation = url }]),
        });

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Fact]
    public async Task GetConfiguration_AnonymousCaller_DescribesOnlyTheConfiguredPublicContext()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await Client.GetAsync(
            new Uri("ServiceProviderConfig?tenant=other", UriKind.Relative),
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var config = body.RootElement;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            0,
            config
                .GetProperty("bulk")
                .GetProperty("maxOperations")
                .GetInt32());

        foreach (var feature in new[]
            {
                "patch",
                "bulk",
                "sort",
                "etag",
                "changePassword",
                "filter",
            })
        {
            Assert.False(
                config
                    .GetProperty(feature)
                    .GetProperty("supported")
                    .GetBoolean(),
                feature);
        }

        Assert.Equal(
            1000,
            config
                .GetProperty("filter")
                .GetProperty("maxResults")
                .GetInt32());

        Assert.False(config.TryGetProperty("securityEvents", out _));
        Assert.False(config.TryGetProperty("pagination", out _));
        Assert.Equal(
            "oauthbearertoken",
            Assert
                .Single(
                    config
                        .GetProperty("authenticationSchemes")
                        .EnumerateArray())
                .GetProperty("type")
                .GetString());
    }

    [Fact]
    public async Task GetConfiguration_LimitsGrant_PublishesCoreCapabilitiesAndDistinctBulkLimits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ServiceProviderConfig", "limits", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var config = body.RootElement;
        Assert.Equal(
            ScimDiscoverySchemas.ServiceProviderConfig.Id,
            Assert
                .Single(
                    config
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(config.TryGetProperty("id", out _));
        foreach (var feature in new[]
            {
                "patch",
                "bulk",
                "filter",
                "changePassword",
                "sort",
                "etag",
            })
        {
            Assert.True(
                config
                    .GetProperty(feature)
                    .GetProperty("supported")
                    .GetBoolean(),
                feature);
        }

        Assert.Equal(
            37,
            config
                .GetProperty("bulk")
                .GetProperty("maxOperations")
                .GetInt32());

        Assert.Equal(
            65536,
            config
                .GetProperty("bulk")
                .GetProperty("maxPayloadSize")
                .GetInt32());

        Assert.Equal(
            83,
            config
                .GetProperty("filter")
                .GetProperty("maxResults")
                .GetInt32());
    }

    [Fact]
    public async Task GetConfiguration_EnhancedGrant_PublishesEffectiveLimitsAndOptionalCapabilities()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ServiceProviderConfig", "enhanced", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var config = body.RootElement;
        Assert.True(
            config
                .GetProperty("patch")
                .GetProperty("supported")
                .GetBoolean());

        Assert.Equal(
            60,
            config
                .GetProperty("filter")
                .GetProperty("maxResults")
                .GetInt32());

        var pagination = config.GetProperty("pagination");
        Assert.True(
            pagination
                .GetProperty("cursor")
                .GetBoolean());

        Assert.True(
            pagination
                .GetProperty("index")
                .GetBoolean());

        Assert.Equal(
            60,
            pagination
                .GetProperty("maxPageSize")
                .GetInt32());

        Assert.Equal(
            30,
            pagination
                .GetProperty("defaultPageSize")
                .GetInt32());

        Assert.False(pagination.TryGetProperty("cursorTimeout", out _));
        Assert.Equal("request", Text(config, "securityEvents", "asyncRequest"));
    }
}
