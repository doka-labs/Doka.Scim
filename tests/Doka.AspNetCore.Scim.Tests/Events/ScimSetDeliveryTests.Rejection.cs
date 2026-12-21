using Doka.AspNetCore.Scim.Events;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData("invalid_request")]
    [InlineData("invalid_key")]
    [InlineData("invalid_issuer")]
    [InlineData("invalid_audience")]
    [InlineData("authentication_failed")]
    [InlineData("access_denied")]
    public async Task SendNext_ReceiverRejectsWithARecognizedCategory_ThrowsTheCategoryAndBlocksTheOriginal(
        string code
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeRejectingReceiver(host, code, cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var sender = RejectionSender(host);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;

        // Act
        var error = await Record.ExceptionAsync(() => sender.SendNextAsync(host.Actor, "account", cancellationToken));

        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);

        // Assert
        var failure = Assert.IsType<HttpRequestException>(error, exactMatch: false);
        Assert.Equal(HttpStatusCode.BadRequest, failure.StatusCode);
        Assert.DoesNotContain("remote private detail", failure.ToString(), StringComparison.Ordinal);
        Assert.Equal(
            code,
            Assert.IsType<ScimSetRejectionException>(failure)
                .ErrorCode);

        Assert.NotNull(state);
        Assert.Equal(ScimPushResult.Blocked, state.Outcome);
        Assert.Null(state.Acknowledged);
    }

    [Theory]
    [InlineData("Invalid_Audience")]
    [InlineData("unregistered_extension")]
    [InlineData("duplicate")]
    [InlineData("missing-description")]
    [InlineData("wrong-media-type")]
    [InlineData("oversized")]
    [InlineData("malformed")]
    [InlineData("invalid-encoding")]
    public async Task SendNext_ReceiverRejectsWithoutARecognizedCategory_ThrowsAPlainHttpErrorAndBlocksTheOriginal(
        string code
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeRejectingReceiver(host, code, cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var sender = RejectionSender(host);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;

        // Act
        var error = await Record.ExceptionAsync(() => sender.SendNextAsync(host.Actor, "account", cancellationToken));

        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);

        // Assert
        var failure = Assert.IsType<HttpRequestException>(error, exactMatch: false);
        Assert.Equal(HttpStatusCode.BadRequest, failure.StatusCode);
        Assert.DoesNotContain("remote private detail", failure.ToString(), StringComparison.Ordinal);
        Assert.IsType<HttpRequestException>(failure);
        Assert.NotNull(state);
        Assert.Equal(ScimPushResult.Blocked, state.Outcome);
        Assert.Null(state.Acknowledged);
    }

    private static ScimSetTransport RejectionSender(
        SetHost host
    ) => new(
        host.Scoped<IHttpClientFactory>(),
        host.Feeds,
        host.Pushes,
        new ScimSetTransportOptions { MaximumBytes = 128 },
        host.Clock);

    private static void ArrangeRejectingReceiver(
        SetHost host,
        string code,
        CancellationToken cancellationToken
    ) => host.Authority.PushHandler = async http =>
    {
        http.Response.StatusCode = 400;
        http.Response.ContentType = code == "wrong-media-type"
            ? "text/plain"
            : "application/json";

        http.Response.Headers.ContentLanguage = "en";
        if (code == "invalid-encoding")
        {
            byte[] invalid = [.. "{\"err\":\"invalid_key\",\"description\":\""u8, 0xff, .. "\"}"u8];
            await http.Response.Body.WriteAsync(invalid, cancellationToken);

            return;
        }

        var body = code switch
        {
            "duplicate" => """{"err":"invalid_key","err":"invalid_request","description":"remote private detail"}""",
            "missing-description" => """{"err":"invalid_issuer"}""",
            "wrong-media-type" => """{"err":"invalid_key","description":"remote private detail"}""",
            "oversized" => JsonSerializer.Serialize(
                new
                {
                    err = "invalid_key",
                    description = new string('a', 256),
                }),
            "malformed" => "{",
            _ => JsonSerializer.Serialize(
                new
                {
                    err = code,
                    description = "remote private detail",
                }),
        };

        await http.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body), cancellationToken);
    };
}
