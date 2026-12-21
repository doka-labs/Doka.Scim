using System.Globalization;
using System.IO;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimHeaderBudgetTests
{
    public enum Shape
    {
        OneField,
        Repeated,
        Indexed,
    }

    private const int Limit = 1024;
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string Http1Head = "POST " + ScimProviderTestHost.BasePath + "/Users HTTP/1.1\r\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostUsers_Http1HeaderLinesOfExactlyTheLimit_CreatesTheUser(
        bool repeated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var lines = Http1Lines("at-limit", Limit, repeated);

        // Act
        var response = await SendHttp1Async(host, lines + "\r\n" + Body("at-limit"), cancellationToken);

        // Assert
        Assert.Equal(Limit, Encoding.ASCII.GetByteCount(lines));
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "at-limit", cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostUsers_Http1HeaderLinesOneByteOverTheLimit_Returns431BeforeTheProvider(
        bool repeated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var lines = Http1Lines("over-limit", Limit + 1, repeated);

        // Act
        var response = await SendHttp1Async(host, lines + "\r\n" + Body("over-limit"), cancellationToken);

        // Assert
        Assert.Equal(Limit + 1, Encoding.ASCII.GetByteCount(lines));
        AssertHostRejection(response);
        Assert.Equal(0, await CountAsync(host, "over-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http1TrailerFillingTheSharedBudget_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var (lines, trailer) = Http1Trailer(Limit);

        // Act
        var response = await SendHttp1Async(
            host,
            lines + "\r\n" + Chunked("trailer-at-limit") + trailer + "\r\n",
            cancellationToken);

        // Assert
        Assert.Equal(Limit, Encoding.ASCII.GetByteCount(lines) + 2 + Encoding.ASCII.GetByteCount(trailer));
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "trailer-at-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http1TrailerOneByteOverTheSharedBudget_Returns431WithoutCreating()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var (lines, trailer) = Http1Trailer(Limit + 1);

        // Act
        var response = await SendHttp1Async(
            host,
            lines + "\r\n" + Chunked("trailer-over-limit") + trailer + "\r\n",
            cancellationToken);

        // Assert
        Assert.Equal(Limit + 1, Encoding.ASCII.GetByteCount(lines) + 2 + Encoding.ASCII.GetByteCount(trailer));
        AssertHostRejection(response);
        Assert.Equal(0, await CountAsync(host, "trailer-over-limit", cancellationToken));
    }

    [Theory]
    [InlineData(Shape.OneField)]
    [InlineData(Shape.Repeated)]
    [InlineData(Shape.Indexed)]
    public async Task PostUsers_Http2DecodedHeadersOfExactlyTheLimit_CreatesTheUser(
        Shape shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Fields(host, "h2-at-limit", Limit, shape);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-at-limit"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(Limit, ScimHttp2Exchange.DecodedBytes(fields));
        Assert.Equal("201", status);
        Assert.Equal(1, await CountAsync(host, "h2-at-limit", cancellationToken));
    }

    [Theory]
    [InlineData(Shape.OneField, Limit + 1)]
    [InlineData(Shape.Repeated, Limit + 1)]
    [InlineData(Shape.Indexed, Limit + 1)]
    [InlineData(Shape.OneField, 2 * Limit)]
    public async Task PostUsers_Http2DecodedHeadersAboveTheLimit_Returns431BeforeTheProvider(
        Shape shape,
        int decodedBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Fields(host, "h2-over-limit", decodedBytes, shape);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-over-limit"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(decodedBytes, ScimHttp2Exchange.DecodedBytes(fields));
        Assert.Equal("431", status);
        Assert.Equal(0, await CountAsync(host, "h2-over-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2IndexedHeadersAboveTheLimit_CountDecodedBytesNotTransportBytes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Fields(host, "h2-indexed", Limit + 1, Shape.Indexed);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-indexed"),
            null,
            cancellationToken);

        // Assert
        Assert.True(ScimHttp2Exchange.TransportBytes(fields) < Limit);
        Assert.Equal("431", status);
        Assert.Equal(0, await CountAsync(host, "h2-indexed", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2DecodedHeadersAboveTwiceTheLimit_ClosesTheConnectionWithProtocolError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Fields(host, "h2-far-over-limit", 2 * Limit + 1, Shape.OneField);

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-far-over-limit"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal("GOAWAY 1", status);
        Assert.Equal(0, await CountAsync(host, "h2-far-over-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2TrailerBlockOfExactlyTwiceTheLimit_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Base(host, "h2-trailer-at-limit");
        ScimHttp2Field[] trailer = [new("x-t", new string('x', 2 * Limit - 3))];

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-trailer-at-limit"),
            trailer,
            cancellationToken);

        // Assert
        Assert.Equal(2 * Limit, ScimHttp2Exchange.DecodedBytes(trailer));
        Assert.Equal("201", status);
        Assert.Equal(1, await CountAsync(host, "h2-trailer-at-limit", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2TrailerBlockAboveTwiceTheLimit_ClosesTheConnectionWithoutCreating()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var fields = Http2Base(host, "h2-trailer-over-limit");
        ScimHttp2Field[] trailer = [new("x-t", new string('x', 2 * Limit - 2))];

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            fields,
            Body("h2-trailer-over-limit"),
            trailer,
            cancellationToken);

        // Assert
        Assert.Equal(2 * Limit + 1, ScimHttp2Exchange.DecodedBytes(trailer));
        Assert.Equal("GOAWAY 1", status);
        Assert.Equal(0, await CountAsync(host, "h2-trailer-over-limit", cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        HttpProtocols protocols,
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            KestrelLimits = limits => limits.MaxRequestHeadersTotalSize = Limit,
            Protocols = protocols,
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

    private static string Http1Lines(
        string userName,
        int total,
        bool repeated
    )
    {
        var lines = "Host: local\r\nAuthorization: Bearer client\r\nContent-Type: application/scim+json\r\n"
            + "Content-Length: "
            + Encoding
                .ASCII
                .GetByteCount(Body(userName))
                .ToString(CultureInfo.InvariantCulture)
            + "\r\nConnection: close\r\n"
            + (repeated
                ? "X-P: y\r\n"
                : string.Empty);

        return lines + Pad("X-P", total - lines.Length);
    }

    private static (string Lines, string Trailer) Http1Trailer(
        int total
    )
    {
        const string lines = "Host: local\r\nAuthorization: Bearer client\r\nContent-Type: application/scim+json\r\n"
            + "Transfer-Encoding: chunked\r\nConnection: close\r\n";

        // WHY: Kestrel continues the header budget into the trailer section, and the empty line that ends the
        // header section counts against it.
        return (lines, Pad("X-T", total - lines.Length - 2));
    }

    private static string Pad(
        string name,
        int lineBytes
    ) => name + ": " + new string('x', lineBytes - name.Length - 4) + "\r\n";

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
        int total,
        Shape shape
    )
    {
        var fields = Http2Base(host, userName);
        var rest = total - ScimHttp2Exchange.DecodedBytes(fields);
        switch (shape)
        {
            case Shape.OneField:
                fields.Add(new ScimHttp2Field("x-p", new string('x', rest - 3)));
                break;
            case Shape.Repeated:
                fields.Add(new ScimHttp2Field("x-p", "y"));
                fields.Add(new ScimHttp2Field("x-p", new string('x', rest - 4 - 3)));
                break;
            case Shape.Indexed:
            default:
                var value = new string('x', rest / 2 - 3);
                fields.Add(new ScimHttp2Field("x-p", value, AddToTable: true));
                fields.Add(new ScimHttp2Field("x-p", value, FromTable: true));
                if (rest % 2 == 1)
                {
                    fields.Add(new ScimHttp2Field("z", string.Empty));
                }

                break;
        }

        return fields;
    }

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
