using System.IO;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimHeaderCountTests
{
    public enum Http1Shape
    {
        DistinctNames,
        RepeatedName,
        CookieLines,
        JoinedValues,
    }

    public enum Http2Shape
    {
        DistinctNames,
        CookieCrumbs,
        Indexed,
    }

    private const int Limit = 10;
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string Http1Head = "POST " + ScimProviderTestHost.BasePath + "/Users HTTP/1.1\r\n";

    private const string ChunkedLines =
        "Host: local\r\nAuthorization: Bearer client\r\nContent-Type: application/scim+json\r\n"
        + "Transfer-Encoding: chunked\r\nConnection: close\r\n";

    private const int ChunkedFields = 5;

    [Theory]
    [InlineData(Http1Shape.DistinctNames)]
    [InlineData(Http1Shape.RepeatedName)]
    [InlineData(Http1Shape.CookieLines)]
    [InlineData(Http1Shape.JoinedValues)]
    public async Task PostUsers_Http1FieldLinesOfExactlyTheLimit_CreatesTheUser(
        Http1Shape shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var lines = Http1Lines("count-at-limit", Limit, shape);

        // Act
        var response = await SendHttp1Async(host, lines + "\r\n" + Body("count-at-limit"), cancellationToken);

        // Assert
        Assert.Equal(Limit, FieldLines(lines));
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "count-at-limit", cancellationToken));
    }

    [Theory]
    [InlineData(Http1Shape.DistinctNames)]
    [InlineData(Http1Shape.RepeatedName)]
    [InlineData(Http1Shape.CookieLines)]
    public async Task PostUsers_Http1FieldLinesOneOverTheLimit_Returns431BeforeTheProvider(
        Http1Shape shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var lines = Http1Lines("count-over-limit", Limit + 1, shape);

        // Act
        var response = await SendHttp1Async(host, lines + "\r\n" + Body("count-over-limit"), cancellationToken);

        // Assert
        Assert.Equal(Limit + 1, FieldLines(lines));
        AssertHostRejection(response);
        Assert.Equal(0, await CountAsync(host, "count-over-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http1TrailersFillingTheSharedCount_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var trailers = Trailers(Limit - ChunkedFields);

        // Act
        var response = await SendHttp1Async(
            host,
            ChunkedLines + "\r\n" + Chunked("trailer-count-at-limit") + trailers + "\r\n",
            cancellationToken);

        // Assert
        Assert.Equal(Limit, FieldLines(ChunkedLines) + FieldLines(trailers));
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "trailer-count-at-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http1TrailersOneOverTheSharedCount_Returns431WithoutCreating()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var trailers = Trailers(Limit + 1 - ChunkedFields);

        // Act
        var response = await SendHttp1Async(
            host,
            ChunkedLines + "\r\n" + Chunked("trailer-count-over-limit") + trailers + "\r\n",
            cancellationToken);

        // Assert
        Assert.Equal(Limit + 1, FieldLines(ChunkedLines) + FieldLines(trailers));
        AssertHostRejection(response);
        Assert.Equal(0, await CountAsync(host, "trailer-count-over-limit", cancellationToken));
    }

    [Theory]
    [InlineData(Http2Shape.DistinctNames)]
    [InlineData(Http2Shape.CookieCrumbs)]
    [InlineData(Http2Shape.Indexed)]
    public async Task PostUsers_Http2FieldsOfExactlyTheLimit_CreatesTheUser(
        Http2Shape shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Fields(host, "h2-count-at-limit", Limit, shape);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-count-at-limit"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(Limit, fields.Count);
        Assert.Equal("201", status);
        Assert.Equal(1, await CountAsync(host, "h2-count-at-limit", cancellationToken));
    }

    [Theory]
    [InlineData(Http2Shape.DistinctNames, Limit + 1)]
    [InlineData(Http2Shape.CookieCrumbs, Limit + 1)]
    [InlineData(Http2Shape.Indexed, Limit + 1)]
    [InlineData(Http2Shape.DistinctNames, 2 * Limit)]
    public async Task PostUsers_Http2FieldsAboveTheLimit_Returns431BeforeTheProvider(
        Http2Shape shape,
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Fields(host, "h2-count-over-limit", count, shape);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-count-over-limit"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(count, fields.Count);
        Assert.Equal("431", status);
        Assert.Equal(0, await CountAsync(host, "h2-count-over-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2FieldsAboveTwiceTheLimit_ClosesTheConnectionWithProtocolError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Fields(host, "h2-count-far-over", 2 * Limit + 1, Http2Shape.DistinctNames);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-count-far-over"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal("GOAWAY 1", status);
        Assert.Equal(0, await CountAsync(host, "h2-count-far-over", cancellationToken));
    }

    // WHY: The provider starts the deadline of the body reception after it has checked the request, so the running
    // deadline shows that processing has started.
    [Fact]
    public async Task PostUsers_Http2TrailersAfterProcessingStartedUpToTwiceTheLimitInTotal_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken, clock);
        var fields = Http2Base(host, "h2-late-trailers");
        var trailers = Http2Trailers(2 * Limit - fields.Count);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-late-trailers"),
            trailers,
            cancellationToken,
            trailersCancellationToken => clock.PendingAsync(
                new ScimRequestBodyOptions().MaximumReceptionTime,
                trailersCancellationToken));

        // Assert
        Assert.Equal(2 * Limit, fields.Count + trailers.Count);
        Assert.Equal("201", status);
        Assert.Equal(1, await CountAsync(host, "h2-late-trailers", cancellationToken));
    }

    // WHY: Trailers share the request's field counter. When they are parsed before the stream starts processing,
    // the request's own count check sees them and answers 431; otherwise they are accepted up to twice the limit.
    // Either way the request completes as a whole or not at all.
    [Theory]
    [InlineData(Limit + 1)]
    [InlineData(2 * Limit)]
    public async Task PostUsers_Http2TrailersWithTheHeadersAboveTheLimitInTotal_CreateTheUserOrReturn431WithoutEffect(
        int total
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Base(host, "h2-early-trailers");
        var trailers = Http2Trailers(total - fields.Count);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-early-trailers"),
            trailers,
            cancellationToken);

        // Assert
        Assert.Equal(total, fields.Count + trailers.Count);
        Assert.Contains(status, (string[])["201", "431"]);
        var created = await CountAsync(host, "h2-early-trailers", cancellationToken);
        Assert.InRange(created, 0, 1);
        Assert.Equal(status == "201", created == 1);
    }

    [Fact]
    public async Task
        PostUsers_Http2TrailersAfterProcessingStartedAboveTwiceTheLimitInTotal_ClosesTheConnectionWithoutCreating()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken, clock);
        var fields = Http2Base(host, "h2-trailer-count-over");
        var trailers = Http2Trailers(2 * Limit + 1 - fields.Count);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-trailer-count-over"),
            trailers,
            cancellationToken,
            trailersCancellationToken => clock.PendingAsync(
                new ScimRequestBodyOptions().MaximumReceptionTime,
                trailersCancellationToken));

        // Assert
        Assert.Equal(2 * Limit + 1, fields.Count + trailers.Count);
        Assert.Equal("GOAWAY 1", status);
        Assert.Equal(0, await CountAsync(host, "h2-trailer-count-over", cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        HttpProtocols protocols,
        CancellationToken cancellationToken,
        TimeProvider? clock = null
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            KestrelLimits = limits => limits.MaxRequestHeaderCount = Limit,
            Protocols = protocols,
            ConfigureServices = services =>
            {
                if (clock is not null)
                {
                    services.AddSingleton(clock);
                }
            },
        },
        cancellationToken);

    private static string Body(
        string userName
    ) => $$"""{"schemas":["{{UserSchema}}"],"userName":"{{userName}}"}""";

    private static string Chunked(
        string userName
    )
    {
        var body = Body(userName);

        return Encoding
                .ASCII
                .GetByteCount(body)
                .ToString("x", CultureInfo.InvariantCulture)
            + "\r\n"
            + body
            + "\r\n0\r\n";
    }

    private static int FieldLines(
        string lines
    ) => lines.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
        .Length;

    private static string Http1Lines(
        string userName,
        int count,
        Http1Shape shape
    )
    {
        var lines = new StringBuilder(
                "Host: local\r\nAuthorization: Bearer client\r\nContent-Type: application/scim+json\r\n")
            .Append("Content-Length: ")
            .Append(
                Encoding
                    .ASCII
                    .GetByteCount(Body(userName))
                    .ToString(CultureInfo.InvariantCulture))
            .Append("\r\nConnection: close\r\n");

        for (var index = 5; index < count; index++)
        {
            var text = index.ToString(CultureInfo.InvariantCulture);
            lines.Append(
                shape switch
                {
                    Http1Shape.DistinctNames => "X-P" + text + ": y\r\n",
                    Http1Shape.RepeatedName => "X-P: " + text + "\r\n",
                    Http1Shape.CookieLines => "Cookie: c" + text + "=v\r\n",
                    _ => "X-P: a, b, c, d, e, f, g, h, i, j, k, l\r\n",
                });
        }

        return lines.ToString();
    }

    private static string Trailers(
        int count
    ) => string.Concat(
        Enumerable
            .Range(0, count)
            .Select(index => "X-T" + index.ToString(CultureInfo.InvariantCulture) + ": y\r\n"));

    private static List<ScimHttp2Field> Http2Base(
        ScimProviderTestHost host,
        string userName
    ) =>
    [
        new(":method", "POST"),
        new(":scheme", "http"),
        new(":authority", host.Address.Authority),
        new(":path", ScimProviderTestHost.BasePath + "/Users"),
        new("authorization", "Bearer client"),
        new("content-type", "application/scim+json"),
        new(
            "content-length",
            Encoding
                .ASCII
                .GetByteCount(Body(userName))
                .ToString(CultureInfo.InvariantCulture)),
    ];

    private static List<ScimHttp2Field> Http2Fields(
        ScimProviderTestHost host,
        string userName,
        int count,
        Http2Shape shape
    )
    {
        var fields = Http2Base(host, userName);
        var first = true;
        while (fields.Count < count)
        {
            var text = fields.Count.ToString(CultureInfo.InvariantCulture);
            fields.Add(
                shape switch
                {
                    Http2Shape.DistinctNames => new ScimHttp2Field("x-p" + text, "y"),
                    Http2Shape.CookieCrumbs => new ScimHttp2Field("cookie", "c" + text + "=v"),
                    _ => new ScimHttp2Field("x-p", "y", AddToTable: first, FromTable: !first),
                });

            first = false;
        }

        return fields;
    }

    private static List<ScimHttp2Field> Http2Trailers(
        int count
    ) => Enumerable
        .Range(0, count)
        .Select(index => new ScimHttp2Field("x-t" + index.ToString(CultureInfo.InvariantCulture), "y"))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToList();

    private static async Task<string> SendHttp1Async(
        ScimProviderTestHost host,
        string afterRequestLine,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Http1Head + afterRequestLine), cancellationToken);
        using var reader = new StreamReader(stream, Encoding.ASCII);

        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static void AssertHostRejection(
        string response
    )
    {
        Assert.StartsWith("HTTP/1.1 431 Request Header Fields Too Large\r\n", response, StringComparison.Ordinal);
        Assert.Contains("\r\nContent-Length: 0\r\n", response, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer", response, StringComparison.Ordinal);
    }

    private static async Task<int> CountAsync(
        ScimProviderTestHost host,
        string userName,
        CancellationToken cancellationToken
    ) => (await host.ReadAsync(
            HttpMethod.Get,
            "/Users?filter=" + Uri.EscapeDataString($"userName eq \"{userName}\""),
            HttpStatusCode.OK,
            cancellationToken))
        .GetProperty("totalResults")
        .GetInt32();
}
