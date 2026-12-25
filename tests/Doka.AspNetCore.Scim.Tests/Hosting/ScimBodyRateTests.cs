using System.IO;
using System.Net.Sockets;
using Doka.Scim.Protocol.Admission;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

// WHY: The other rate tests set a high artificial rate to end quickly. These run with the rate that
// UseScimKestrelHosting leaves in place, 240 bytes per second after five seconds, far from it on either side so that
// a busy machine does not decide the case.
public sealed class ScimBodyRateTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string Marker = "rate-marker";
    private static readonly TimeSpan s_pace = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task PostUsers_BodyFasterThanTheDefaultMinimumRate_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);

        // Act
        var response = await TrickleAsync(host, "/Users", UserBody(16000), 200, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostUsers_BodySlowerThanTheDefaultMinimumRate_Returns408WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);

        // Act
        var response = await TrickleAsync(host, "/Users", UserBody(16000), 5, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408 ", response, StringComparison.Ordinal);
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Fact]
    public async Task PostUsers_BodyPausesWithinTheDefaultGracePeriod_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var body = UserBody(100);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();

        // Act
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Head("/Users", body.Length) + body[..10]), cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(body[10..]), cancellationToken);
        var response = await ReadAsync(stream, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostUsers_Http2BodyStallsUnderTheDefaultMinimumRate_ResetsOnlyTheStalledStream()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var complete = UserBody(100);

        // Act
        var (first, second) = await ScimHttp2Exchange.CompleteThenStallAsync(
            host.Address,
            Http2Fields(host, complete.Length),
            complete,
            Http2Fields(host, 16000),
            UserBody(100)[..20],
            cancellationToken);

        // Assert
        Assert.Equal("201", first);
        Assert.Equal("RST_STREAM 2", second);
    }

    [Fact]
    public async Task HostRoute_BodySlowerThanTheMinimumRate_IsEndedByTheListener()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = 0;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits =
                    limits => limits.MinRequestBodyDataRate = new MinDataRate(8192, TimeSpan.FromSeconds(2)),
                Protocols = HttpProtocols.Http1,
            },
            cancellationToken,
            routes => routes.MapPost(
                "/host-upload",
                async http =>
                {
                    await http.Request.Body.CopyToAsync(Stream.Null, http.RequestAborted);
                    Interlocked.Increment(ref completed);
                }));

        // Act
        var response = await TrickleAsync(host, "/host-upload", UserBody(16000), 5, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408 ", response, StringComparison.Ordinal);
        Assert.Equal(0, completed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostUsers_BodyNeverCompletes_RunsNoMappingAndStoresNoDeliveryOrJournalEntry(
        bool endedByTheListener
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var mapped = 0;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MinRequestBodyDataRate = endedByTheListener
                    ? new MinDataRate(8192, TimeSpan.FromSeconds(2))
                    : null,
                Protocols = HttpProtocols.Http1,
                DeliveryProfile = Delivery(),
                Mapped = () => Interlocked.Increment(ref mapped),
                ConfigureServices = services => services.AddSingleton(
                    new ScimRequestBodyOptions
                    {
                        MaximumReceptionTime = endedByTheListener
                            ? TimeSpan.FromMinutes(5)
                            : TimeSpan.FromSeconds(1),
                    }),
            },
            cancellationToken);

        // Act
        var response = await TrickleAsync(host, "/Users", UserBody(16000), 5, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408 ", response, StringComparison.Ordinal);
        Assert.Equal(0, mapped);
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2ReceptionWindowExpires_KeepsTheOtherStreamAndReleasesThePermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MinRequestBodyDataRate = null,
                Protocols = HttpProtocols.Http2,
                ConfigureServices = services => services
                    .AddSingleton(new ScimRequestBodyOptions { MaximumReceptionTime = TimeSpan.FromSeconds(1) })
                    .AddSingleton(
                        new ScimAdmissionOptions
                        {
                            Capacity = 1,
                            AllowWaiting = true,
                            MaximumWait = TimeSpan.FromSeconds(30),
                        }),
            },
            cancellationToken);

        var complete = UserBody(100);

        // Act
        var (first, second) = await ScimHttp2Exchange.CompleteThenStallAsync(
            host.Address,
            Http2Fields(host, complete.Length),
            complete,
            Http2Fields(host, 16000),
            UserBody(100)[..20],
            cancellationToken);

        using var next = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal("201", first);
        Assert.Equal("408", second);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }

    /// <summary>The delivery of the user name to a target of the host.</summary>
    internal static ScimDeliveryProfile Delivery() => new(
        ScimProviderTestPolicy.TenantId,
        ScimProviderTestPolicy.SourceId,
        "application",
        "names",
        1,
        ScimIdentityResourceTypes.User,
        [new ScimFilterPath(null, "userName", null), new ScimFilterPath(null, "nickName", null)]);

    private static Task<ScimProviderTestHost> StartAsync(
        HttpProtocols protocols,
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            KestrelLimits = _ => { },
            Protocols = protocols,
        },
        cancellationToken);

    private static string UserBody(
        int length
    ) => $$"""{"schemas":["{{UserSchema}}"],"userName":"{{Marker}}"}""".PadLeft(length);

    private static string Head(
        string path,
        int length
    ) => "POST "
        + ScimProviderTestHost.BasePath
        + path
        + " HTTP/1.1\r\nHost: local\r\nAuthorization: Bearer client\r\nContent-Type: application/scim+json\r\n"
        + "Content-Length: "
        + length.ToString(CultureInfo.InvariantCulture)
        + "\r\nConnection: close\r\n\r\n";

    private static List<ScimHttp2Field> Http2Fields(
        ScimProviderTestHost host,
        int length
    ) =>
    [
        new(":method", "POST"),
        new(":scheme", "http"),
        new(":authority", host.Address.Authority),
        new(":path", ScimProviderTestHost.BasePath + "/Users"),
        new("authorization", "Bearer client"),
        new("content-type", "application/scim+json"),
        new("content-length", length.ToString(CultureInfo.InvariantCulture)),
    ];

    /// <summary>Sends the body in pieces of the given size every 100 ms until it ends or an answer arrives.</summary>
    private static async Task<string> TrickleAsync(
        ScimProviderTestHost host,
        string path,
        string body,
        int piece,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Head(path, body.Length)), cancellationToken);
        var reading = ReadAsync(stream, cancellationToken);
        for (var sent = 0; sent < body.Length && !reading.IsCompleted; sent += piece)
        {
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes(body[sent..Math.Min(sent + piece, body.Length)]),
                cancellationToken);

            await Task.WhenAny(reading, Task.Delay(s_pace, cancellationToken));
        }

        return await reading;
    }

    private static async Task<string> ReadAsync(
        NetworkStream stream,
        CancellationToken cancellationToken
    )
    {
        using var received = new MemoryStream();
        var buffer = new byte[4096];
        try
        {
            while (await stream.ReadAsync(buffer, cancellationToken) is > 0 and var read)
            {
                received.Write(buffer, 0, read);
            }
        }
        catch (IOException error) when (error.InnerException is SocketException
            {
                SocketErrorCode: SocketError.ConnectionReset,
            })
        {
            // WHY: The server closes after its answer while the client still sends; the reset must not discard the
            // answer that was read.
        }

        return Encoding.ASCII.GetString(received.ToArray());
    }
}
