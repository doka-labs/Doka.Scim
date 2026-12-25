using System.Security.Authentication;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimTransportSecurityTests
{
    private const string User = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"a"}""";

    // WHY: The named members for TLS 1.0 and 1.1 are obsolete, and BCP 195 forbids negotiating these versions.
    // https://www.rfc-editor.org/rfc/rfc9325#section-3.1.1
    private const SslProtocols Tls10 = (SslProtocols)0xC0;
    private const SslProtocols Tls11 = (SslProtocols)0x300;

    [Theory]
    [InlineData("GET", "/Users", true)]
    [InlineData("GET", "/Users", false)]
    [InlineData("POST", "/Users", true)]
    [InlineData("GET", "/ServiceProviderConfig", false)]
    public async Task Send_PlainHttpToHostWithTransportSecurity_Returns403WithScimErrorBeforeAuthentication(
        string method,
        string path,
        bool authenticated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            TransportSecurity = true,
            TransportConfirmed = false,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            method == "POST"
                ? User
                : null,
            authenticated);

        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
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
            "403",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "This service requires a connection secured with TLS.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    [Fact]
    public async Task Head_PlainHttpToHostWithTransportSecurity_Returns403WithTheErrorHeadersAndNoBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var written = new ScimWrittenBody();
        var policy = new ScimProviderTestPolicy
        {
            TransportSecurity = true,
            TransportConfirmed = false,
            EndpointConvention = written.Capture,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Head, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, written.Bytes);
    }

    [Theory]
    [InlineData("GET", "/Users", true)]
    [InlineData("GET", "/Users", false)]
    [InlineData("POST", "/Users", true)]
    [InlineData("GET", "/ServiceProviderConfig", false)]
    [InlineData("GET", "/Unknown", true)]
    public async Task Send_PlainHttpWithoutConfirmedTransport_Returns403WithScimError(
        string method,
        string path,
        bool authenticated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { TransportConfirmed = false };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            method == "POST"
                ? User
                : null,
            authenticated);

        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            "This service requires a connection secured with TLS.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    [Fact]
    public async Task Send_PlainHttpWithoutConfirmedTransport_CreatesNoUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { TransportConfirmed = false };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        using (var rejected = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, User))
        {
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        }

        // Act
        var users = await host.CountAsync<ScimUser>(cancellationToken);

        // Assert
        Assert.Equal(0, users);
    }

    [Fact]
    public async Task Send_PlainHttpConfirmedByTheProxyTransportAuthority_IsServed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { TransportConfirmed = true };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/Users")]
    [InlineData("/Schemas")]
    public async Task Send_PlainHttpToSingleFeatureEntryPoints_Returns403WithScimError(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Mapping = ScimTestMapping.DiscoveryAndResources,
            TransportConfirmed = false,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Send_PlainHttpConfirmedForSingleFeatureEntryPoints_IsServed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { Mapping = ScimTestMapping.DiscoveryAndResources };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(Tls10)]
    [InlineData(Tls11)]
    public async Task Send_TlsHandshakeBelowVersion12_Returns403WithScimError(
        SslProtocols protocol
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            TransportConfirmed = false,
            Handshake = protocol,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(
            "This service requires a connection secured with TLS.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    [Theory]
    [InlineData(SslProtocols.Tls12)]
    [InlineData(SslProtocols.Tls13)]
    public async Task Send_TlsHandshakeOfVersion12Or13_IsServed(
        SslProtocols protocol
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            TransportConfirmed = false,
            Handshake = protocol,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
