using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("""{"sets":null}""")]
    [InlineData("""{"sets":{"":"invalid"}}""")]
    [InlineData("""{"sets":{},"sets":{}}""")]
    [InlineData("""{"sets":{},"moreAvailable":"false"}""")]
    [InlineData("""{"sets":{},"extension":"invalid-utf8"}""")]
    [InlineData("""{"sets":{"event":"invalid-utf8"}}""")]
    public async Task Collect_MalformedPollEnvelopeFromThePeer_Throws502WithoutAcknowledgment(
        string payload
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var requests = 0;
        host.Authority.PollHandler = async http =>
        {
            Interlocked.Increment(ref requests);
            http.Response.ContentType = "application/json";
            var bytes = Encoding.UTF8.GetBytes(payload);
            var invalid = bytes
                .AsSpan()
                .IndexOf("invalid-utf8"u8);

            if (invalid >= 0)
            {
                bytes[invalid] = 0xff;
            }

            await http.Response.Body.WriteAsync(bytes, http.RequestAborted);
        };

        // Act
        var error = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        // Assert
        Assert.Equal(
            502,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task Collect_ValidZeroEventReplyToTheErrorAcknowledgment_ReturnsZero()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var peer = new ErrorAcknowledgmentPeer("""{"sets":{},"moreAvailable":true}""");
        host.Authority.PollHandler = peer.HandleAsync;

        // Act
        var collected = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);

        // Assert
        Assert.Equal(0, collected);
        Assert.Equal(2, peer.Requests);
        Assert.Equal(
            0,
            peer
                .Acknowledgment
                .GetProperty("maxEvents")
                .GetInt32());

        Assert.True(
            peer
                .Acknowledgment
                .GetProperty("setErrs")
                .TryGetProperty("event", out _));
    }

    [Theory]
    [InlineData("""{"sets":{},"moreAvailable":0}""")]
    [InlineData("""{"sets":{"unexpected":"extra"}}""")]
    public async Task Collect_InvalidZeroEventReplyToTheErrorAcknowledgment_Throws502(
        string reply
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var peer = new ErrorAcknowledgmentPeer(reply);
        host.Authority.PollHandler = peer.HandleAsync;

        // Act
        var error = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        // Assert
        Assert.Equal(
            502,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(2, peer.Requests);
        Assert.Equal(
            0,
            peer
                .Acknowledgment
                .GetProperty("maxEvents")
                .GetInt32());

        Assert.True(
            peer
                .Acknowledgment
                .GetProperty("setErrs")
                .TryGetProperty("event", out _));
    }

    [Fact]
    public async Task Collect_FeedChangesBeforeTheReceiptIsStored_Throws409WithoutStoringTheEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/pending", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        var authority = host.Authority;
        var requests = 0;
        authority.PollHandler = async http =>
        {
            var first = Interlocked.Increment(ref requests) == 1;
            authority.DisclosureRevision = "updated";
            await WriteSetsAsync(http, first, id, original);
        };

        // Act
        var failure = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        host.Authority.DisclosureRevision = null;
        var received = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);
        var sent = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(1, requests);
        Assert.Null(received);
        Assert.Null(
            Assert.IsType<ScimSetEvidence>(sent, exactMatch: false)
                .Acknowledged);
    }

    [Fact]
    public async Task Collect_FeedChangesAfterTheReceiptIsStored_Throws409AndLeavesTheEventUnacknowledged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/pending", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        var authority = host.Authority;
        host.Db.SavedChanges += (_, _) => authority.DisclosureRevision = "updated";
        var requests = 0;
        host.Authority.PollHandler = http => WriteSetsAsync(
            http,
            Interlocked.Increment(ref requests) == 1,
            id,
            original);

        // Act
        var failure = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        host.Authority.DisclosureRevision = null;
        var received = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);
        var sent = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(1, requests);
        Assert.NotNull(received);
        Assert.Null(
            Assert.IsType<ScimSetEvidence>(sent, exactMatch: false)
                .Acknowledged);
    }

    [Fact]
    public async Task Collect_PeerPageOverTheItemLimit_Throws502AndKeepsThePendingOriginalWithoutAReceipt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/pending", cancellationToken);
        var sets = new JsonObject { [id] = await host.OriginalAsync("account", id, cancellationToken) };
        var limit = host.Scoped<ScimSetTransportOptions>()
            .MaximumItems;

        for (var index = 0; index < limit; index++)
        {
            sets.Add(index.ToString(CultureInfo.InvariantCulture), "invalid");
        }

        var body = Encoding.UTF8.GetBytes(new JsonObject { ["sets"] = sets }.ToJsonString());
        var requests = 0;
        host.Authority.PollHandler = async http =>
        {
            Interlocked.Increment(ref requests);
            http.Response.ContentType = "application/json";
            await http.Response.Body.WriteAsync(body, http.RequestAborted);
        };

        // Act
        var error = await Record.ExceptionAsync(() => host.Transport.CollectAsync(
            host.Actor,
            "account",
            true,
            cancellationToken));

        var received = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);
        var sent = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.Equal(
            502,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(1, requests);
        Assert.Null(received);
        Assert.Null(
            Assert.IsType<ScimSetEvidence>(sent, exactMatch: false)
                .Acknowledged);
    }

    private static async Task WriteSetsAsync(
        HttpContext http,
        bool first,
        string id,
        string original
    )
    {
        http.Response.ContentType = "application/json";
        var sets = new JsonObject();
        if (first)
        {
            sets.Add(id, original);
        }

        await JsonSerializer.SerializeAsync(
            http.Response.Body,
            new JsonObject { ["sets"] = sets },
            cancellationToken: http.RequestAborted);
    }

    private sealed class ErrorAcknowledgmentPeer
    {
        private readonly string _reply;
        private int _requests;

        public ErrorAcknowledgmentPeer(
            string reply
        )
        {
            _reply = reply;
        }

        internal int Requests => Volatile.Read(ref _requests);
        internal JsonElement Acknowledgment { get; private set; }

        internal async Task HandleAsync(
            HttpContext http
        )
        {
            var first = Interlocked.Increment(ref _requests) == 1;
            if (!first)
            {
                using var ack = await JsonDocument.ParseAsync(
                    http.Request.Body,
                    cancellationToken: http.RequestAborted);

                Acknowledgment = ack.RootElement.Clone();
            }

            http.Response.ContentType = "application/json";
            await http.Response.Body.WriteAsync(
                Encoding.UTF8.GetBytes(
                    first
                        ? """{"sets":{"event":"invalid"}}"""
                        : _reply),
                http.RequestAborted);
        }
    }
}
