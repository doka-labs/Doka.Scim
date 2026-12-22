namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimHelpPageTests
{
    [Fact]
    public async Task PostHelp_AuthorizedCaller_Returns405WithTheReadMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, HelpPath, cancellationToken, "{}");

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["GET", "HEAD", "OPTIONS"], response.Content.Headers.Allow);
    }

    [Fact]
    public async Task GetHelp_HostSwitchesThePageOff_Returns404AndLinksNoPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = s_capabilities,
            ConfigureServices = services => services.AddSingleton(new ScimHelpOptions { Enabled = false }),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var configuration = await ReadAsync(host, "/ServiceProviderConfig", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(configuration.TryGetProperty("documentationUri", out _));
    }

    [Fact]
    public async Task GetHelp_CallerMayReadNoDiscoveryDocument_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy();
        policy.DeniedDiscovery.UnionWith(
        [
            ScimDiscoveryEndpoint.Schemas, ScimDiscoveryEndpoint.ResourceTypes,
            ScimDiscoveryEndpoint.ServiceProviderConfig,
        ]);

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public void CreateCatalog_ResourceRouteAtTheHelpPage_ThrowsArgumentException()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition("Help", HelpPath, ScimIdentitySchemas.User);

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([type]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public async Task GetHelp_IfMatchNamesATag_Returns412()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, ScimProviderTestHost.BasePath + HelpPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation("If-Match", "\"v1\"");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    private static Task<JsonElement> ReadAsync(
        ScimProviderTestHost host,
        string path,
        CancellationToken cancellationToken
    ) => host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);

    private static ScimProviderTestPolicy Policy() => new() { Capabilities = s_capabilities };

    private static JsonElement.ArrayEnumerator Resources(
        JsonElement list
    ) => list
        .GetProperty("Resources")
        .EnumerateArray();

    private static string Encoded(
        JsonElement owner,
        string name
    ) => HtmlEncoder.Default.Encode(
        owner
            .GetProperty(name)
            .GetString()
        ?? string.Empty);

    private static string Cell(
        JsonElement owner,
        string name
    ) => "<td>" + Encoded(owner, name) + "</td>";

    private static string Header(
        HttpResponseMessage response,
        string name
    ) => string.Join(",", response.Headers.GetValues(name));

    private sealed class HostSections : IScimHelpContent
    {
        public ValueTask<IReadOnlyList<ScimHelpSection>> GetSectionsAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryAccess? access,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IReadOnlyList<ScimHelpSection>>(
        [
            new ScimHelpSection(
                "Sign-in <b>now</b>",
                "Ask <script>alert(1)</script> for a token.\r\n\r\nContact the service desk."),
        ]);
    }

    private sealed class EntraAdministration : IScimEntraProfileAuthority
    {
        public bool CanManage(
            ScimProvisioningScope administrator,
            string connectionId
        ) => administrator.ActorId == "administrator";

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimEntraConflict rule,
            string resourceId
        ) => false;

        public string DescribeWriteConflict(
            ScimEntraConflict rule
        ) => "Compatibility conflict.";
    }
}
