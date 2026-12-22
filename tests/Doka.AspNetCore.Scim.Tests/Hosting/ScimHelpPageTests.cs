namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimHelpPageTests
{
    private const string HelpPath = "/ServiceProviderConfig/help";
    private const string HelpUrl = "https://scim.example/scim/v2/ServiceProviderConfig/help";

    private static readonly ScimServiceCapabilities s_capabilities = new(
        [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Bearer token.")],
        bulkMaxOperations: 37,
        bulkMaxPayloadSize: 65536);

    [Fact]
    public async Task GetConfiguration_HostSetsNoReference_LinksTheGeneratedHelpPageThatAnswersOverHttp()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);

        // Act
        var (status, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        var link = new Uri(
            configuration
                .GetProperty("documentationUri")
                .GetString()
            ?? string.Empty);

        using var page = await host.Client.GetAsync(new Uri(link.AbsolutePath, UriKind.Relative), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(HelpUrl, link.AbsoluteUri);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetConfiguration_HostSetsReference_PublishesTheHostReference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities(
                [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Bearer token.")],
                documentation: new Uri("https://docs.example/scim")),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (status, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            "https://docs.example/scim",
            configuration
                .GetProperty("documentationUri")
                .GetString());
    }

    [Fact]
    public async Task GetHelp_AuthenticatedCaller_ShowsEveryResourceTypeSchemaAndAttributeOfItsDiscovery()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        var types = await ReadAsync(host, "/ResourceTypes", cancellationToken);
        var schemas = await ReadAsync(host, "/Schemas", cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Null(response.Headers.ETag);
        foreach (var type in Resources(types))
        {
            Assert.Contains(Cell(type, "name"), page, StringComparison.Ordinal);
            Assert.Contains(Cell(type, "endpoint"), page, StringComparison.Ordinal);
        }

        foreach (var schema in Resources(schemas))
        {
            Assert.Contains(Encoded(schema, "id"), page, StringComparison.Ordinal);
            foreach (var attribute in schema
                .GetProperty("attributes")
                .EnumerateArray())
            {
                Assert.Contains(Cell(attribute, "name"), page, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task GetHelp_AuthenticatedCaller_ShowsTheCapabilitiesAndRulesOfItsConnection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        var configuration = await ReadAsync(host, "/ServiceProviderConfig", cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bulk = configuration.GetProperty("bulk");
        Assert.Contains("operations per request: " + bulk.GetProperty("maxOperations"), page, StringComparison.Ordinal);

        Assert.Contains("bytes per request: " + bulk.GetProperty("maxPayloadSize"), page, StringComparison.Ordinal);

        Assert.Contains("Service root: <code>https://scim.example/scim/v2</code>", page, StringComparison.Ordinal);
        Assert.Contains(
            "Compatibility profile of your connection: <code>Default</code>",
            page,
            StringComparison.Ordinal);

        Assert.DoesNotContain("Your connection rejects", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Your connection requires", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetHelp_ActivatedEntraChannelThatRejectsUnknownMembersAndRequiresIfMatch_StatesTheRules()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = s_capabilities,
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    "strict",
                    ScimChannelKind.Scim,
                    ScimTestChannels.All,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(ScimTestChannels.Full)
                        .ToList())
                {
                    TenantId = ScimProviderTestPolicy.TenantId,
                    RejectUnknownMembers = true,
                    RequireIfMatch = true,
                    CompatibilityProfile = ScimCompatibilityProfile.Entra,
                },
            ],
            ChannelOf = _ => "strict",
            ConfigureServices = services => services.AddSingleton<IScimEntraProfileAuthority, EntraAdministration>(),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.ActivateEntraAsync("client", cancellationToken);
        var user = await host.CreateUserAsync("alice", cancellationToken);
        var (unknownStatus, unknown) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob","undeclared":1}""");

        var (replaceStatus, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/"
            + user
                .GetProperty("id")
                .GetString(),
            cancellationToken,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}""");

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Compatibility profile of your connection: <code>Entra</code>", page, StringComparison.Ordinal);
        Assert.Contains(
            "with status "
            + (int)unknownStatus
            + " and <code>"
            + unknown
                .GetProperty("scimType")
                .GetString()
            + "</code>",
            page,
            StringComparison.Ordinal);

        Assert.Contains(
            "naming an entity tag on PUT, PATCH, DELETE of an existing resource; without one the answer is status "
            + (int)replaceStatus,
            page,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetHelp_ChannelHidesAnAttribute_LeavesItOutOfThePage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = s_capabilities,
            ChannelGrant = type => ScimTestChannels.Except(type, path => path == "nickName", _ => false),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<td>displayName</td>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<td>nickName</td>", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetHelp_AnonymousCaller_ShowsOnlyWhatItsDiscoveryShows()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken, authenticated: false);

        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h2>Capabilities</h2>", page, StringComparison.Ordinal);
        Assert.Contains("Sign in to see", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<h2>Schemas</h2>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<h2>Resource types</h2>", page, StringComparison.Ordinal);
        Assert.DoesNotContain(ScimIdentitySchemas.User.Id, page, StringComparison.Ordinal);
        Assert.DoesNotContain("Compatibility profile", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetHelp_HostSectionWithMarkup_ShowsTheSectionAsEncodedText()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = s_capabilities,
            ConfigureServices = services => services.AddSingleton<IScimHelpContent>(new HostSections()),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h2>Sign-in &lt;b&gt;now&lt;/b&gt;</h2>", page, StringComparison.Ordinal);
        Assert.Contains(
            "<p>Ask &lt;script&gt;alert(1)&lt;/script&gt; for a token.</p>",
            page,
            StringComparison.Ordinal);

        Assert.Contains("<p>Contact the service desk.</p>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", page, StringComparison.Ordinal);
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", Header(response, "Content-Security-Policy"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
    }

    [Fact]
    public async Task HeadHelp_AuthorizedCaller_ReturnsTheHeadersOfGetWithoutBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        using var get = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await get.Content.ReadAsByteArrayAsync(cancellationToken);

        // Act
        using var head = await host.SendAsync(HttpMethod.Head, HelpPath, cancellationToken);
        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(get.Content.Headers.ContentType, head.Content.Headers.ContentType);
        Assert.Equal(page.Length, head.Content.Headers.ContentLength);
        Assert.Equal(get.Headers.CacheControl, head.Headers.CacheControl);
        Assert.Empty(content);
    }

    [Fact]
    public async Task OptionsHelp_AuthorizedCaller_Returns204WithTheReadMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Options, HelpPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["GET", "HEAD", "OPTIONS"], response.Content.Headers.Allow);
    }

    [Fact]
    public async Task GetHelp_IfNoneMatchWildcard_Returns304WithoutBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, ScimProviderTestHost.BasePath + HelpPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation("If-None-Match", "*");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Empty(content);
    }
}
