using System.Security.Authentication;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    // WHY: The named members for TLS 1.0 and 1.1 are obsolete, and BCP 195 forbids negotiating these versions.
    // https://www.rfc-editor.org/rfc/rfc9325#section-3.1.1
    private const SslProtocols Tls10 = (SslProtocols)0xC0;
    private const SslProtocols Tls11 = (SslProtocols)0x300;

    [Fact]
    public async Task PostPoll_HttpsConnectionReportedAsHttp_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = PollOver(host, "https", "http");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PostPoll_HttpConnectionReportedAsHttps_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = PollOver(host, "http", "https");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(SslProtocols.Tls12, "Poll")]
    [InlineData(SslProtocols.Tls13, "Poll")]
    [InlineData(SslProtocols.Tls12, "Push")]
    [InlineData(SslProtocols.Tls13, "Push")]
    public async Task PostSet_ReportedHandshakeOfASupportedVersion_PassesTheTransportCheck(
        SslProtocols protocol,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = SetOverReportedHandshake(host, protocol, route);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(
            route == "Poll"
                ? HttpStatusCode.OK
                : HttpStatusCode.Accepted,
            response.StatusCode);
    }

    [Theory]
    [InlineData(Tls10, "Poll")]
    [InlineData(Tls11, "Poll")]
    [InlineData(Tls10, "Push")]
    [InlineData(Tls11, "Push")]
    public async Task PostSet_ReportedHandshakeBelowVersion12_Returns404(
        SslProtocols protocol,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = SetOverReportedHandshake(host, protocol, route);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("client")]
    public async Task Collect_UserInfoInTheConfiguredPeer_ThrowsTrustedPeerRequired(
        string userInfo
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.Endpoint = new Uri("https://" + userInfo + "@" + host.Authority.Endpoint.Authority);

        // Act
        var error = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal("SET delivery requires a trusted HTTPS peer.", error.Message);
    }

    [Fact]
    public async Task Collect_FragmentInTheConfiguredPeer_ThrowsTrustedPeerRequired()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.Endpoint = new Uri(host.Authority.Endpoint, "/#fragment");

        // Act
        var error = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal("SET delivery requires a trusted HTTPS peer.", error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deliver_PeerRedirectsToAnotherAddress_FailsWithoutCallingThatAddress(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var called = new ConcurrentQueue<string>();
        host.Authority.PushHandler = http => RedirectAsync(http, "/moved/Push", called);
        host.Authority.PollHandler = http => RedirectAsync(http, "/moved/Poll", called);

        // Act
        var error = await Record.ExceptionAsync(() => push
            ? host.Transport.SendNextAsync(host.Actor, "account", cancellationToken)
            : host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken));

        // Assert
        Assert.NotNull(error);
        Assert.DoesNotContain("/moved/", Assert.Single(called), StringComparison.Ordinal);
    }

    private static Task RedirectAsync(
        HttpContext http,
        string location,
        ConcurrentQueue<string> called
    )
    {
        called.Enqueue(http.Request.Path);
        http.Response.StatusCode = StatusCodes.Status307TemporaryRedirect;
        http.Response.Headers.Location = location;

        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deliver_PeerWithoutTls_ThrowsTrustedPeerRequiredAndLeavesTheEventUnacknowledged(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.Endpoint = host.Address("http");

        // Act
        var error = await Record.ExceptionAsync(() => push
            ? host.Transport.SendNextAsync(host.Actor, "account", cancellationToken)
            : host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken));

        var sent = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);
        var received = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal("SET delivery requires a trusted HTTPS peer.", error.Message);
        Assert.Null(
            Assert.IsType<ScimSetEvidence>(sent, exactMatch: false)
                .Acknowledged);

        Assert.Null(received);
    }

    [Theory]
    [InlineData("Push", "text/plain", "application/secevent+jwt")]
    [InlineData("Poll", "text/plain", "application/json")]
    public async Task PostSet_UnsupportedMediaType_Returns415WithTheAcceptedMediaType(
        string endpoint,
        string mediaType,
        string acceptedMediaType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = new StringContent("fixture", Encoding.ASCII, mediaType);

        // Act
        using var response = await host.Client.PostAsync(
            new Uri("/Events/account/" + endpoint, UriKind.Relative),
            request,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        await AssertScimErrorAsync(response, "415", cancellationToken);
        Assert.Equal(acceptedMediaType, Assert.Single(response.Headers.GetValues("Accept")));
        Assert.False(response.Headers.Contains("Accept-Encoding"));
    }

    [Theory]
    [InlineData("Push", "application/secevent+jwt", "unknown")]
    [InlineData("Poll", "application/json", "unknown")]
    [InlineData("Push", "application/secevent+jwt", "unknown, gzip")]
    public async Task PostSet_UnsupportedContentCoding_Returns415WithTheAcceptedCodings(
        string endpoint,
        string mediaType,
        string coding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = new StringContent("fixture", Encoding.ASCII, mediaType);
        request.Headers.Add("Content-Encoding", coding);

        // Act
        using var response = await host.Client.PostAsync(
            new Uri("/Events/account/" + endpoint, UriKind.Relative),
            request,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        await AssertScimErrorAsync(response, "415", cancellationToken);
        Assert.Equal("br, deflate, gzip", string.Join(", ", response.Headers.GetValues("Accept-Encoding")));
        Assert.False(response.Headers.Contains("Accept"));
    }

    [Theory]
    [InlineData(true, "issuer", "audience", "invalid_key")]
    [InlineData(false, "unknown", "audience", "invalid_issuer")]
    [InlineData(false, "issuer", "unrelated", "invalid_audience")]
    public async Task PostPush_TokenFailingVerification_Returns400WithAnEnglishSetErrorAndStoresNoReceipt(
        bool wrongKey,
        string issuer,
        string audience,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var forged = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var token = ScimSetCodec.Sign(
            issuer,
            audience,
            "txn",
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            host.Clock.GetUtcNow(),
            new SigningCredentials(
                new ECDsaSecurityKey(
                    wrongKey
                        ? forged
                        : host.Signer),
                SecurityAlgorithms.EcdsaSha256));

        // Act
        using var denied = await host.PostSetAsync(token, cancellationToken);
        using var json = JsonDocument.Parse(await denied.Content.ReadAsByteArrayAsync(cancellationToken));
        var receipt = await host.Feeds.RecoverAsync(
            host.Actor,
            "account",
            true,
            new JsonWebToken(token).Id,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal("application/json", denied.Content.Headers.ContentType?.MediaType);
        Assert.Equal("en", Assert.Single(denied.Content.Headers.ContentLanguage));
        Assert.Equal(expected, Text(json.RootElement, "err"));
        Assert.False(string.IsNullOrWhiteSpace(Text(json.RootElement, "description")));
        Assert.Null(receipt);
    }

    private static HttpRequestMessage SetOverReportedHandshake(
        SetHost host,
        SslProtocols protocol,
        string route
    )
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(host.Address("http"), "/Events/account/" + route));

        request.Headers.Add("X-Test-Reported-Scheme", "https");
        request.Headers.Add("X-Test-Reported-Handshake", ((int)protocol).ToString(CultureInfo.InvariantCulture));

        request.Content = route == "Poll"
            ? new StringContent("""{"returnImmediately":true}""", Encoding.UTF8, "application/json")
            : new StringContent(
                ScimSetCodec.Sign(
                    "issuer",
                    "audience",
                    "txn",
                    "/Users/1",
                    ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
                    host.Clock.GetUtcNow(),
                    host.Signing),
                Encoding.ASCII,
                "application/secevent+jwt");

        return request;
    }

    private static HttpRequestMessage PollOver(
        SetHost host,
        string transport,
        string reportedScheme
    )
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(host.Address(transport), "/Events/account/Poll"));
        request.Headers.Add("X-Test-Reported-Scheme", reportedScheme);
        request.Content = new StringContent("{\"returnImmediately\":true}", Encoding.UTF8, "application/json");

        return request;
    }
}
