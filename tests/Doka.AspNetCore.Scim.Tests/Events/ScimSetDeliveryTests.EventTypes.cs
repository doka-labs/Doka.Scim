using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>Every event type of the profile over both transports, once in its form and once outside of it.</summary>
public sealed partial class ScimSetDeliveryTests
{
    private const string UserData = """{"data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"id":"1"}}""";
    private const string UserChange = """{"data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"]}}""";
    private const string UnknownEvent = "urn:example:event:unknown";

    private const string UserPatchData = """
        {"data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"remove","path":"title"}]}}
        """;

    public static TheoryData<string, string> EventsInTheirForm => new()
    {
        { ScimEventUris.FeedAdd, "{}" },
        { ScimEventUris.FeedRemove, "{}" },
        { ScimEventUris.CreateNotice, """{"attributes":["userName"]}""" },
        { ScimEventUris.CreateFull, UserData },
        { ScimEventUris.PutNotice, """{"attributes":["userName"]}""" },
        { ScimEventUris.PutFull, UserChange },
        { ScimEventUris.PatchNotice, """{"attributes":["userName"]}""" },
        { ScimEventUris.PatchFull, UserPatchData },
        { ScimEventUris.Delete, "{}" },
        { ScimEventUris.Activate, "{}" },
        { ScimEventUris.Deactivate, "{}" },
        { ScimEventUris.AsyncResponse, """{"method":"DELETE","status":"204"}""" },
    };

    public static TheoryData<string, string> EventsOutsideTheirForm => new()
    {
        { ScimEventUris.FeedAdd, """{"attributes":[]}""" },
        { ScimEventUris.FeedRemove, """{"data":{}}""" },
        { ScimEventUris.CreateNotice, "{}" },
        { ScimEventUris.CreateFull, "{}" },
        { ScimEventUris.PutNotice, "{}" },
        { ScimEventUris.PutFull, "{}" },
        { ScimEventUris.PatchNotice, "{}" },
        { ScimEventUris.PatchFull, "{}" },
        { ScimEventUris.Delete, """{"version":"W/\"1\""}""" },
        { ScimEventUris.Activate, """{"attributes":[]}""" },
        { ScimEventUris.Deactivate, """{"data":{}}""" },
        { ScimEventUris.AsyncResponse, """{"method":"DELETE","status":"99"}""" },
        { UnknownEvent, "{}" },
    };

    [Theory]
    [MemberData(nameof(EventsInTheirForm))]
    public async Task PostPush_EventInItsForm_Returns202AndStoresTheOriginal(
        string uri,
        string payload
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(host, (uri, payload));

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(token, await ReceivedAsync(host, token, cancellationToken));
    }

    [Theory]
    [MemberData(nameof(EventsOutsideTheirForm))]
    public async Task PostPush_EventOutsideItsForm_ReturnsInvalidRequestWithoutAReceipt(
        string uri,
        string payload
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(host, (uri, payload));

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", Text(json.RootElement, "err"));
        Assert.Null(await ReceivedAsync(host, token, cancellationToken));
    }

    // WHY: One unknown description makes the token ambiguous, and a partial acceptance would confirm all of it.
    [Fact]
    public async Task PostPush_KnownAndUnknownEventInOneToken_ReturnsInvalidRequestWithoutAReceipt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(host, (ScimEventUris.Activate, "{}"), (UnknownEvent, "{}"));

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", Text(json.RootElement, "err"));
        Assert.Null(await ReceivedAsync(host, token, cancellationToken));
    }

    // WHY: RFC 9967 lets one token describe several aspects of one transaction, for example a change and the
    // deactivation that it causes. https://www.rfc-editor.org/rfc/rfc9967#section-2.2
    [Fact]
    public async Task PostPush_TwoKnownEventsOfOneTransaction_Returns202AndStoresTheOriginal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(
            host,
            (ScimEventUris.PatchNotice, """{"attributes":["active"]}"""),
            (ScimEventUris.Deactivate, "{}"));

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(token, await ReceivedAsync(host, token, cancellationToken));
    }

    [Theory]
    [MemberData(nameof(EventsInTheirForm))]
    public async Task Collect_EventInItsForm_StoresAndAcknowledgesIt(
        string uri,
        string payload
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(host, (uri, payload));
        var peer = new OfferingPeer(token);
        host.Authority.PollHandler = peer.HandleAsync;

        // Act
        var collected = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);

        // Assert
        Assert.Equal(1, collected);
        Assert.Equal(token, await ReceivedAsync(host, token, cancellationToken));
        Assert.Equal(
            [new JsonWebToken(token).Id],
            peer
                .Answer
                .GetProperty("ack")
                .EnumerateArray()
                .Select(id => id.GetString()));
    }

    [Theory]
    [MemberData(nameof(EventsOutsideTheirForm))]
    public async Task Collect_EventOutsideItsForm_ReportsInvalidRequestWithoutAReceipt(
        string uri,
        string payload
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(host, (uri, payload));
        var peer = new OfferingPeer(token);
        host.Authority.PollHandler = peer.HandleAsync;

        // Act
        var collected = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);

        // Assert
        Assert.Equal(0, collected);
        Assert.Null(await ReceivedAsync(host, token, cancellationToken));
        Assert.False(peer.Answer.TryGetProperty("ack", out _));
        Assert.Equal(
            "invalid_request",
            Text(
                peer
                    .Answer
                    .GetProperty("setErrs")
                    .GetProperty(new JsonWebToken(token).Id),
                "err"));
    }

    /// <summary>Signs a token without the codec of the product, so a wrong form reaches the receiver.</summary>
    private static string SignEvents(
        SetHost host,
        params (string Uri, string Payload)[] events
    )
    {
        var described = new JsonObject();
        foreach (var (uri, payload) in events)
        {
            described[uri] = JsonNode.Parse(payload);
        }

        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "audience",
            ["txn"] = "transaction",
            ["jti"] = "peer-event",
            ["iat"] = host
                .Clock
                .GetUtcNow()
                .ToUnixTimeSeconds(),
            ["sub_id"] = new JsonObject
            {
                ["format"] = "scim",
                ["uri"] = "/Users/1",
            },
            ["events"] = described,
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            host.Signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }

    private static Task<string?> ReceivedAsync(
        SetHost host,
        string token,
        CancellationToken cancellationToken
    ) => host.Feeds.RecoverAsync(host.Actor, "account", true, new JsonWebToken(token).Id, cancellationToken);

    /// <summary>A peer that offers one token and records the answer to it.</summary>
    private sealed class OfferingPeer
    {
        private readonly string _token;
        private int _requests;

        internal OfferingPeer(
            string token
        )
        {
            _token = token;
        }

        internal JsonElement Answer { get; private set; }

        internal async Task HandleAsync(
            HttpContext http
        )
        {
            var first = Interlocked.Increment(ref _requests) == 1;
            if (!first)
            {
                using var body = await JsonDocument.ParseAsync(
                    http.Request.Body,
                    cancellationToken: http.RequestAborted);

                Answer = body.RootElement.Clone();
            }

            await WriteSetsAsync(http, first, new JsonWebToken(_token).Id, _token);
        }
    }
}
