using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    [Fact]
    public async Task DeleteSchemas_CallerWithoutDiscoveryAccess_Returns404BeforeTheMethodCheck()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Delete, "Schemas", "no-discovery", cancellationToken);
        using var error = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
        Assert.Equal("Resource not found.", Text(error.RootElement, "detail"));
    }

    [Fact]
    public async Task PostSchemas_FilterParameter_Returns405BeforeTheFilterCheck()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Post, "Schemas?filter=a", "accounts", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(s_readMethods, response.Content.Headers.Allow);
    }

    [Fact]
    public async Task GetResourceType_IdNotASingleSegmentWithFilter_Returns403BeforeTheIdCheck()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("/alias/escaped?filter=a", "accounts", cancellationToken);
        using var error = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Filtering discovery resources is forbidden.", Text(error.RootElement, "detail"));
    }

    [Fact]
    public async Task GetResourceType_IdNotASingleSegmentWithInvalidSelection_Returns400ForTheIdBeforeTheSelection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("/alias/escaped?attributes=name[", "accounts", cancellationToken);
        using var error = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("The resource identifier must be a single path segment.", Text(error.RootElement, "detail"));
    }

    [Fact]
    public async Task GetResourceType_UnknownIdWithInvalidSelection_Returns404BeforeTheSelection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes/Unknown?attributes=name[", "accounts", cancellationToken);
        using var error = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Resource not found.", Text(error.RootElement, "detail"));
    }

    [Fact]
    public async Task GetSchemas_InvalidSelectionWithIfNoneMatch_IgnoresTheSelectionAndReturns304()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Get,
            "Schemas?attributes=name[",
            "accounts",
            "*",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
    }

    [Fact]
    public async Task GetSchemas_IfMatchOfAnotherTag_Returns412WithoutContentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("Schemas", UriKind.Relative));
        request.Headers.Add("Authorization", "Bearer accounts");
        request.Headers.TryAddWithoutValidation("If-Match", "\"other\"");

        // Act
        using var response = await Client.SendAsync(request, cancellationToken);
        using var error = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.Equal("A request precondition was not met.", Text(error.RootElement, "detail"));
    }

    [Fact]
    public async Task GetConfiguration_AccessWithdrawnBeforeTheSearchNarrowing_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities(
                [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Bearer token")]),
        };

        var configurationReads = 0;
        policy.BeforeDiscovery = (endpoint, _) =>
        {
            if (endpoint == ScimDiscoveryEndpoint.ServiceProviderConfig
                && ++configurationReads == 2)
            {
                policy.DeniedDiscovery.Add(ScimDiscoveryEndpoint.ServiceProviderConfig);
            }

            return Task.CompletedTask;
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/ServiceProviderConfig", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(2, configurationReads);
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("source")]
    [InlineData("service base")]
    public async Task GetConfiguration_InventoryChangedBeforeTheSearchNarrowing_Returns404(
        string changed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resolver = new ChangingResolver(changed, true);
        await using var app = await StartSynchronousProviderAsync(cancellationToken, resolver: resolver);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(client, "ServiceProviderConfig", "any", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(2, resolver.Reads);
    }

    [Fact]
    public async Task GetConfiguration_InventoryUnchangedBeforeTheSearchNarrowing_ReturnsTheConfiguration()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resolver = new ChangingResolver(null, true);
        await using var app = await StartSynchronousProviderAsync(cancellationToken, resolver: resolver);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(client, "ServiceProviderConfig", "any", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, resolver.Reads);
    }

    [Fact]
    public async Task GetConfiguration_NoCapabilitiesForTheCaller_Returns404WithoutAskingForTheSearchNarrowing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resolver = new ChangingResolver(null, false);
        await using var app = await StartSynchronousProviderAsync(cancellationToken, resolver: resolver);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(client, "ServiceProviderConfig", "any", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1, resolver.Reads);
    }

    [Fact]
    public async Task GetResourceType_IdInAnotherCase_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes/user", "accounts", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentLocation);
    }

    /// <summary>Grants the service configuration and changes one part of the inventory on the second read.</summary>
    private sealed class ChangingResolver : IScimDiscoveryAccessResolver
    {
        private readonly string? _changed;
        private readonly bool _withCapabilities;
        private int _reads;

        internal ChangingResolver(
            string? changed,
            bool withCapabilities
        )
        {
            _changed = changed;
            _withCapabilities = withCapabilities;
        }

        internal int Reads => Volatile.Read(ref _reads);

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            var second = Interlocked.Increment(ref _reads) == 2;
            var changed = second
                ? _changed
                : null;

            return ValueTask.FromResult<ScimDiscoveryAccess?>(
                new ScimDiscoveryAccess(
                    changed == "tenant"
                        ? "other-tenant"
                        : "tenant",
                    changed == "source"
                        ? "other-source"
                        : "source",
                    new Uri(
                        changed == "service base"
                            ? "https://other.example/scim"
                            : "https://trusted.example/scim"),
                    _ => true,
                    (_, _) => true,
                    capabilities: _withCapabilities
                        ? new ScimServiceCapabilities(
                            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Bearer token")])
                        : null));
        }
    }
}
