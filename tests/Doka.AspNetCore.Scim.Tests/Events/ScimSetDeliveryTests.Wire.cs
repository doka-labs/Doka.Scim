using System.IO;
using System.Security.Authentication;
using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task SendNext_PublishedEvent_PostsTheCompactSetAsSecurityEventJwtThatAcceptsJson()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        var captured = new CapturedRequest();
        host.Authority.PushHandler = async http =>
        {
            await captured.ReadAsync(http);
            http.Response.StatusCode = StatusCodes.Status202Accepted;
        };

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.True(sent);
        Assert.Equal("POST", captured.Method);
        Assert.Equal("https", captured.Scheme);
        Assert.Equal("application/secevent+jwt", captured.ContentType);
        Assert.Equal("application/json", captured.Accept);
        Assert.Equal(original, captured.Body);
    }

    [Fact]
    public async Task Collect_FirstPoll_PostsAJsonPollWithoutAcknowledgments()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var captured = new CapturedRequest();
        host.Authority.PollHandler = async http =>
        {
            await captured.ReadAsync(http);
            await WriteSetsAsync(http, false, string.Empty, string.Empty);
        };

        // Act
        var collected = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);
        using var poll = JsonDocument.Parse(captured.Body);

        // Assert
        Assert.Equal(0, collected);
        Assert.Equal(1, captured.Requests);
        Assert.Equal("POST", captured.Method);
        Assert.Equal("https", captured.Scheme);
        Assert.Equal("application/json", captured.ContentType);
        Assert.True(
            poll
                .RootElement
                .GetProperty("returnImmediately")
                .GetBoolean());

        Assert.False(poll.RootElement.TryGetProperty("ack", out _));
        Assert.False(poll.RootElement.TryGetProperty("setErrs", out _));
    }

    [Fact]
    public async Task Collect_SetReceivedAgainAfterALostAcknowledgment_AcknowledgesItAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        var requests = 0;
        JsonElement acknowledgment = default;
        host.Authority.PollHandler = async http =>
        {
            var request = Interlocked.Increment(ref requests);
            if (request == 2)
            {
                http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            if (request == 4)
            {
                using var body = await JsonDocument.ParseAsync(
                    http.Request.Body,
                    cancellationToken: http.RequestAborted);

                acknowledgment = body.RootElement.Clone();
            }

            await WriteSetsAsync(http, request is 1 or 3, id, original);
        };

        await ArrangeFailureAsync<HttpRequestException>(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        // Act
        var collected = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);
        var received = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Equal(1, collected);
        Assert.Equal(4, requests);
        Assert.Equal(
            [id],
            acknowledgment
                .GetProperty("ack")
                .EnumerateArray()
                .Select(item => item.GetString()));

        Assert.Equal(original, received);
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("a.b.c")]
    [InlineData("e30.e30.e30")]
    public async Task PostPush_UnparseableToken_Returns400InvalidRequestWithAJsonDescription(
        string token
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        using var denied = await host.PostSetAsync(token, cancellationToken);
        using var json = JsonDocument.Parse(await denied.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal("application/json", denied.Content.Headers.ContentType?.MediaType);
        Assert.Equal("en", Assert.Single(denied.Content.Headers.ContentLanguage));
        Assert.Equal("invalid_request", Text(json.RootElement, "err"));
        Assert.False(string.IsNullOrWhiteSpace(Text(json.RootElement, "description")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostPush_UnsignedTokenWithValidClaims_Returns400AndStoresNoReceipt(
        bool keepSignature
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var signed = ScimSetCodec.Sign(
            "issuer",
            "audience",
            "txn",
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            host.Clock.GetUtcNow(),
            host.Signing);

        var parts = signed.Split('.');
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"secevent+jwt"}""");
        var unsigned = header
            + "."
            + parts[1]
            + "."
            + (keepSignature
                ? parts[2]
                : string.Empty);

        // Act
        using var denied = await host.PostSetAsync(unsigned, cancellationToken);
        var receipt = await host.Feeds.RecoverAsync(
            host.Actor,
            "account",
            true,
            new JsonWebToken(signed).Id,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Null(receipt);
    }

    [Fact]
    public async Task PostPush_InvalidTokenWithAnUnsupportedAcceptLanguage_DescribesTheErrorInEnglish()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var content = new StringContent("not-a-token", Encoding.ASCII, "application/secevent+jwt");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/Events/account/Push", UriKind.Relative));
        request.Content = content;
        request.Headers.AcceptLanguage.ParseAdd("de-DE");

        // Act
        using var denied = await host.Client.SendAsync(request, cancellationToken);
        using var json = JsonDocument.Parse(await denied.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal("en", Assert.Single(denied.Content.Headers.ContentLanguage));
        Assert.Equal(
            "The body is not a security event that this feed accepts. Check its form, claims and event types.",
            Text(json.RootElement, "description"));
    }

    [Theory]
    [InlineData(SslProtocols.Tls12, "Poll")]
    [InlineData(SslProtocols.Tls13, "Poll")]
    [InlineData(SslProtocols.Tls12, "Push")]
    [InlineData(SslProtocols.Tls13, "Push")]
    public async Task PostSet_TlsHandshakeOfASupportedVersion_IsServed(
        SslProtocols protocol,
        string route
    )
    {
        // Arrange
        Assert.SkipWhen(
            protocol == SslProtocols.Tls13 && OperatingSystem.IsMacOS(),
            "The .NET 10 macOS TLS backend cannot select TLS 1.3. Run this case on Linux.");

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var client = host.CreateClient(protocol);
        using var content = route == "Poll"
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

        // Act
        using var response = await client.PostAsync(
            new Uri("/Events/account/" + route, UriKind.Relative),
            content,
            cancellationToken);

        // Assert
        Assert.Equal(
            route == "Poll"
                ? HttpStatusCode.OK
                : HttpStatusCode.Accepted,
            response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deliver_PeerCertificateThePlatformCannotValidate_FailsTheHandshakeAndAcknowledgesNothing(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        await using var services = host.PlatformClientPublisher();
        await using var scope = services.CreateAsyncScope();
        var transport = scope.ServiceProvider.GetRequiredService<ScimSetTransport>();

        // Act
        var error = await Record.ExceptionAsync(() => push
            ? transport.SendNextAsync(host.Actor, "account", cancellationToken)
            : transport.CollectAsync(host.Actor, "account", true, cancellationToken));

        var sent = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);
        var received = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);
        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);

        // Assert
        Assert.Equal(
            HttpRequestError.SecureConnectionError,
            Assert.IsType<HttpRequestException>(error)
                .HttpRequestError);

        Assert.Null(
            Assert.IsType<ScimSetEvidence>(sent, exactMatch: false)
                .Acknowledged);

        Assert.Null(received);
        Assert.Equal(
            push
                ? ScimPushResult.Blocked
                : null,
            state?.Outcome);
    }

    [Fact]
    public async Task AddScimProvider_SetClient_OffersOnlyTls12AndTls13()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        services.AddLogging();
        services.AddScimProvider();
        await using var provider = services.BuildServiceProvider();

        // Act
        var handler = provider
            .GetRequiredService<IHttpMessageHandlerFactory>()
            .CreateHandler("Doka.Scim.SET");

        while (handler is DelegatingHandler { InnerHandler: { } inner })
        {
            handler = inner;
        }

        var primary = Assert.IsType<HttpClientHandler>(handler);

        // Assert
        Assert.Equal(SslProtocols.Tls12 | SslProtocols.Tls13, primary.SslProtocols);
        Assert.Null(primary.ServerCertificateCustomValidationCallback);
    }

    [Fact]
    public async Task Collect_PeerRefusesThePollWith400AndABody_ThrowsWithoutStoringOrAcknowledging()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        var requests = 0;
        host.Authority.PollHandler = async http =>
        {
            Interlocked.Increment(ref requests);
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            http.Response.ContentType = "application/json";
            await http.Response.WriteAsync(
                new JsonObject { ["sets"] = new JsonObject { [id] = original } }.ToJsonString(),
                http.RequestAborted);
        };

        // Act
        var error = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        var received = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Equal(
            HttpStatusCode.BadRequest,
            Assert.IsType<HttpRequestException>(error)
                .StatusCode);

        Assert.Equal(1, requests);
        Assert.Null(received);
    }

    /// <summary>The first request a peer double received, as the transmitting or polling provider sent it.</summary>
    private sealed class CapturedRequest
    {
        private int _requests;

        internal int Requests => Volatile.Read(ref _requests);
        internal string? Method { get; private set; }
        internal string? Scheme { get; private set; }
        internal string? ContentType { get; private set; }
        internal string? Accept { get; private set; }
        internal string Body { get; private set; } = string.Empty;

        internal async Task ReadAsync(
            HttpContext http
        )
        {
            if (Interlocked.Increment(ref _requests) != 1)
            {
                return;
            }

            Method = http.Request.Method;
            Scheme = http.Request.Scheme;
            ContentType = http.Request.ContentType;
            Accept = http.Request.Headers.Accept.ToString();
            using var reader = new StreamReader(http.Request.Body, Encoding.UTF8);
            Body = await reader.ReadToEndAsync(http.RequestAborted);
        }
    }
}
