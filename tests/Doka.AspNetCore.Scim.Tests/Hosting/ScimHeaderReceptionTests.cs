using System.Globalization;
using System.IO;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

// WHY: Kestrel checks deadlines on a one-second heartbeat, so every wait here exceeds the one-second reception
// budget by more than one heartbeat; a budget that still ran would have ended the request.
public sealed class ScimHeaderReceptionTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private static readonly TimeSpan s_budget = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_beyondBudget = TimeSpan.FromSeconds(2.5);

    [Fact]
    public async Task PostUsers_BodyArrivesAfterTheHeaderBudget_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        using var connection = await Connection.OpenAsync(host, cancellationToken);

        // Act
        await connection.WriteAsync(Head("late-body", close: true), cancellationToken);
        await Task.Delay(s_beyondBudget, cancellationToken);
        await connection.WriteAsync(Body("late-body"), cancellationToken);
        var status = await connection.ReadStatusAsync(cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 201 ", status, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "late-body", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_TrailersArriveAfterTheHeaderBudget_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        using var connection = await Connection.OpenAsync(host, cancellationToken);
        var body = Body("late-trailer");

        // Act
        await connection.WriteAsync(
            Request("Transfer-Encoding: chunked\r\nConnection: close\r\n")
            + Encoding
                .ASCII
                .GetByteCount(body)
                .ToString("x", CultureInfo.InvariantCulture)
            + "\r\n"
            + body
            + "\r\n0\r\n",
            cancellationToken);

        await Task.Delay(s_beyondBudget, cancellationToken);
        await connection.WriteAsync("X-T: y\r\n\r\n", cancellationToken);
        var status = await connection.ReadStatusAsync(cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 201 ", status, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "late-trailer", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_ProcessingOutlastsTheHeaderBudget_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken, new SlowCommands("slow-user"));
        using var connection = await Connection.OpenAsync(host, cancellationToken);
        var started = TimeProvider.System.GetTimestamp();

        // Act
        await connection.WriteAsync(Head("slow-user", close: true) + Body("slow-user"), cancellationToken);
        var status = await connection.ReadStatusAsync(cancellationToken);

        // Assert
        Assert.True(TimeProvider.System.GetElapsedTime(started) > s_beyondBudget);
        Assert.StartsWith("HTTP/1.1 201 ", status, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "slow-user", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_KeepAliveIdleLongerThanTheHeaderBudget_CreatesTheNextUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        using var connection = await Connection.OpenAsync(host, cancellationToken);
        await connection.WriteAsync(Head("before-idle", close: false) + Body("before-idle"), cancellationToken);
        await connection.ReadResponseAsync(cancellationToken);

        // Act
        await Task.Delay(s_beyondBudget, cancellationToken);
        await connection.WriteAsync(Head("after-idle", close: true) + Body("after-idle"), cancellationToken);
        var status = await connection.ReadStatusAsync(cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 201 ", status, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "after-idle", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_NextRequestHeadersIncompleteAfterTheBudget_Returns408AndKeepsTheEarlierUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        using var connection = await Connection.OpenAsync(host, cancellationToken);
        await connection.WriteAsync(Head("earlier", close: false) + Body("earlier"), cancellationToken);
        await connection.ReadResponseAsync(cancellationToken);

        // Act
        await connection.WriteAsync(
            "POST "
            + ScimProviderTestHost.BasePath
            + "/Users HTTP/1.1\r\nHost: local\r\nAuthorization: Bearer client\r\nX-Wait: ",
            cancellationToken);

        var response = await connection.ReadToEndAsync(cancellationToken);

        // Assert
        Assert.Equal(s_budget, HeaderBudget(host));
        Assert.StartsWith("HTTP/1.1 408 Request Timeout\r\n", response, StringComparison.Ordinal);
        Assert.Contains("\r\nContent-Length: 0\r\n", response, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer", response, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "earlier", cancellationToken));
        Assert.Equal(1, await TotalAsync(host, cancellationToken));
    }

    // WHY: Kestrel aborts the connection when this deadline expires, so its GOAWAY with INTERNAL_ERROR can be lost
    // to the reset; under parallel load the client usually sees only the reset.
    [Fact]
    public async Task PostUsers_Http2HeaderBlockWithoutContinuationAfterTheBudget_ClosesTheConnectionWithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        ScimHttp2Field[] fields =
        [
            new(":method", "POST"),
            new(":scheme", "http"),
            new(":authority", host.Address.Authority),
            new(":path", ScimProviderTestHost.BasePath + "/Users"),
            new("authorization", "Bearer client"),
        ];

        // Act
        var outcome = await ScimHttp2Exchange.SendIncompleteHeadersAsync(host.Address, fields, cancellationToken);

        // Assert
        Assert.Equal(s_budget, HeaderBudget(host));
        Assert.Contains(outcome, (string[])["GOAWAY 2", ScimHttp2Exchange.Reset]);
        Assert.Equal(0, await TotalAsync(host, cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        HttpProtocols protocols,
        CancellationToken cancellationToken,
        params IInterceptor[] interceptors
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            KestrelLimits = limits => limits.RequestHeadersTimeout = s_budget,
            Protocols = protocols,
            Interceptors = interceptors,
        },
        cancellationToken);

    // WHY: Kestrel reads its header deadline from these options; a 408 alone could also come from the 30-second
    // default.
    private static TimeSpan HeaderBudget(
        ScimProviderTestHost host
    ) => host.Services.GetRequiredService<IOptions<KestrelServerOptions>>()
        .Value.Limits.RequestHeadersTimeout;

    private static string Body(
        string userName
    ) => $$"""{"schemas":["{{UserSchema}}"],"userName":"{{userName}}"}""";

    private static string Request(
        string fields
    ) => "POST "
        + ScimProviderTestHost.BasePath
        + "/Users HTTP/1.1\r\nHost: local\r\nAuthorization: Bearer client\r\n"
        + "Content-Type: application/scim+json\r\n"
        + fields
        + "\r\n";

    private static string Head(
        string userName,
        bool close
    ) => Request(
        "Content-Length: "
        + Encoding
            .ASCII
            .GetByteCount(Body(userName))
            .ToString(CultureInfo.InvariantCulture)
        + "\r\n"
        + (close
            ? "Connection: close\r\n"
            : string.Empty));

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

    private static async Task<int> TotalAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => (await host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken))
        .GetProperty("totalResults")
        .GetInt32();

    private sealed class Connection : IDisposable
    {
        private readonly StreamReader _reader;
        private readonly NetworkStream _stream;
        private readonly TcpClient _tcp;

        private Connection(
            TcpClient tcp
        )
        {
            _tcp = tcp;
            _stream = tcp.GetStream();
            _reader = new StreamReader(_stream, Encoding.ASCII);
        }

        public void Dispose()
        {
            _reader.Dispose();
            _stream.Dispose();
            _tcp.Dispose();
        }

        internal static async Task<Connection> OpenAsync(
            ScimProviderTestHost host,
            CancellationToken cancellationToken
        )
        {
            var tcp = new TcpClient();
            await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);

            return new Connection(tcp);
        }

        internal async Task WriteAsync(
            string text,
            CancellationToken cancellationToken
        ) => await _stream.WriteAsync(Encoding.ASCII.GetBytes(text), cancellationToken);

        internal async Task<string> ReadStatusAsync(
            CancellationToken cancellationToken
        ) => await _reader.ReadLineAsync(cancellationToken) ?? string.Empty;

        internal Task<string> ReadToEndAsync(
            CancellationToken cancellationToken
        ) => _reader.ReadToEndAsync(cancellationToken);

        // WHY: Reads one complete response with its Content-Length body, so the next request on the same
        // connection starts on a clean boundary.
        internal async Task ReadResponseAsync(
            CancellationToken cancellationToken
        )
        {
            var length = 0;
            while (await _reader.ReadLineAsync(cancellationToken) is { Length: > 0 } line)
            {
                if (line.StartsWith("Content-Length: ", StringComparison.OrdinalIgnoreCase))
                {
                    length = int.Parse(line["Content-Length: ".Length..], CultureInfo.InvariantCulture);
                }
            }

            var body = new char[length];
            await _reader.ReadBlockAsync(body, cancellationToken);
        }
    }

    private sealed class SlowCommands : DbCommandInterceptor
    {
        private readonly string _marker;

        internal SlowCommands(
            string marker
        )
        {
            _marker = marker;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command
                .Parameters
                .Cast<DbParameter>()
                .Any(parameter => parameter.Value is string text && text.Contains(_marker, StringComparison.Ordinal)))
            {
                await Task.Delay(s_beyondBudget, cancellationToken);
            }

            return result;
        }
    }
}
