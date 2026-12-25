using System.IO;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Doka.Scim.Protocol.Admission;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

// WHY: A Bulk that patches many users with long display names has a small request and a response far larger than
// the transport buffers. A client that stops reading then makes the native minimum response rate fail while the
// response is already under way and every change is stored.
public sealed class ScimSlowResponseTests
{
    private const int Users = 60;
    private const string Marker = "response-marker";
    private const string ErrorSchema = "urn:ietf:params:scim:api:messages:2.0:Error";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const int ResponseRateNotSatisfied = 28;

    // WHY: A client that stops reading resumes only after Kestrel logged closing the connection for the minimum
    // response data rate (event 28), so the case does not depend on how fast the machine is.
    private static readonly TimeSpan s_grace = TimeSpan.FromSeconds(2);

    // WHY: A client that keeps reading is not a case about time. Its grace period is beyond anything a busy machine
    // needs for one write, so the limit can only be met by a client that stops reading.
    private static readonly TimeSpan s_graceOfAReadingClient = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task PostBulk_Http1ClientStopsReading_AbortsTheResponseAndKeepsTheStoredUsers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await StartAsync(HttpProtocols.Http1, s_grace, cancellationToken, log);
        var patch = await PatchAllAsync(host, cancellationToken);

        // Act
        var (declared, received, end) = await DownloadHttp1Async(
            host,
            patch,
            resumeToken => log.WaitForAsync(ResponseRateNotSatisfied, resumeToken),
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 200 ", received, StringComparison.Ordinal);
        Assert.True(Encoding.UTF8.GetByteCount(received) < declared);
        Assert.Equal(ScimHttp2Exchange.Reset, end);
        Assert.DoesNotContain(ErrorSchema, received, StringComparison.Ordinal);
        Assert.Equal(Users, await PatchedAsync(host, cancellationToken));
        AssertQuietLog(log);
    }

    [Fact]
    public async Task PostBulk_Http1ClientReadsPromptly_ReceivesTheWholeResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, s_graceOfAReadingClient, cancellationToken);
        var patch = await PatchAllAsync(host, cancellationToken);

        // Act
        var (declared, received, end) = await DownloadHttp1Async(
            host,
            patch,
            _ => Task.CompletedTask,
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 200 ", received, StringComparison.Ordinal);
        Assert.Equal(
            declared,
            Encoding.UTF8.GetByteCount(received[(received.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]));

        Assert.Equal("closed", end);
        Assert.Equal(Users, await PatchedAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PostBulk_ClientPausesLongerThanTheDefaultGracePeriod_ReceivesTheWholeResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxResponseBufferSize = 4096,
                Protocols = HttpProtocols.Http1,
            },
            cancellationToken);

        var patch = await PatchAllAsync(host, cancellationToken);

        // Act
        // WHY: Kestrel gives a write as long as its size needs at the minimum rate, so 240 bytes per second leave
        // hours for a response of megabytes and the grace period alone does not end it.
        var (declared, received, end) = await DownloadHttp1Async(
            host,
            patch,
            resumeToken => Task.Delay(TimeSpan.FromSeconds(7), resumeToken),
            cancellationToken);

        // Assert
        Assert.Equal("closed", end);
        Assert.Equal(
            declared,
            Encoding.UTF8.GetByteCount(received[(received.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]));
    }

    [Fact]
    public async Task PostBulk_ClientStopsReading_KeepsEveryMappingAndDeliveryAndReleasesThePermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var mapped = new StrongBox<int>();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits =>
                {
                    limits.MinResponseDataRate = new MinDataRate(100000000, s_grace);
                    limits.MaxResponseBufferSize = 4096;
                },
                Protocols = HttpProtocols.Http1,
                Log = log,
                DeliveryProfile = ScimBodyRateTests.Delivery(),
                Mapped = () => Interlocked.Increment(ref mapped.Value),
                ConfigureServices = services => services.AddSingleton(
                    new ScimAdmissionOptions
                    {
                        Capacity = 1,
                        AllowWaiting = true,
                        MaximumWait = TimeSpan.FromSeconds(30),
                    }),
            },
            cancellationToken);

        var patch = await PatchAllAsync(host, cancellationToken);
        var mappedBefore = Volatile.Read(ref mapped.Value);
        var deliveriesBefore = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);

        // Act
        var (_, _, end) = await DownloadHttp1Async(
            host,
            patch,
            resumeToken => log.WaitForAsync(ResponseRateNotSatisfied, resumeToken),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttp2Exchange.Reset, end);
        Assert.Equal(Users, await PatchedAsync(host, cancellationToken));
        Assert.Equal(Users, Volatile.Read(ref mapped.Value) - mappedBefore);
        Assert.Equal(Users, await host.CountAsync<ScimDeliveryMessage>(cancellationToken) - deliveriesBefore);
    }

    [Fact]
    public async Task PostBulk_Http2ClientStopsReading_AbortsTheResponseAndKeepsTheStoredUsers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await StartAsync(HttpProtocols.Http2, s_grace, cancellationToken, log);
        var patch = await PatchAllAsync(host, cancellationToken);

        // Act
        var download = await ScimHttp2Exchange.DownloadAfterAsync(
            host.Address,
            Http2Fields(host),
            patch,
            resumeToken => log.WaitForAsync(ResponseRateNotSatisfied, resumeToken),
            cancellationToken);

        // Assert
        Assert.Contains(download.End, (string[])["GOAWAY 2", ScimHttp2Exchange.Reset, "closed"]);
        Assert.True(download.Body.Length < Users * 60000);
        Assert.DoesNotContain(ErrorSchema, Encoding.UTF8.GetString(download.Body), StringComparison.Ordinal);
        Assert.Equal(Users, await PatchedAsync(host, cancellationToken));
        AssertQuietLog(log);
    }

    [Fact]
    public async Task PostBulk_Http2ClientReadsPromptly_ReceivesTheWholeResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, s_graceOfAReadingClient, cancellationToken);
        var patch = await PatchAllAsync(host, cancellationToken);

        // Act
        var download = await ScimHttp2Exchange.DownloadAfterAsync(
            host.Address,
            Http2Fields(host),
            patch,
            _ => Task.CompletedTask,
            cancellationToken);

        // Assert
        Assert.Equal("200", download.Status);
        Assert.Equal("complete", download.End);
        using var response = JsonDocument.Parse(download.Body);
        Assert.Equal(
            Users,
            response
                .RootElement
                .GetProperty("Operations")
                .GetArrayLength());

        Assert.Equal(Users, await PatchedAsync(host, cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        HttpProtocols protocols,
        TimeSpan grace,
        CancellationToken cancellationToken,
        ScimTestLog? log = null
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            KestrelLimits = limits =>
            {
                limits.MinResponseDataRate = new MinDataRate(100000000, grace);
                limits.MaxResponseBufferSize = 4096;
            },
            Protocols = protocols,
            Log = log,
        },
        cancellationToken);

    // WHY: Creates the users through the ordinary client and returns the Bulk that patches each of them.
    private static async Task<string> PatchAllAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var name = Marker + new string('x', 60000);
        var creations = Enumerable
            .Range(0, Users)
            .Select(index
                => FormattableString.Invariant(
                    $$$"""{"method":"POST","path":"/Users","bulkId":"b{{{index}}}","data":{"schemas":""")
                + FormattableString.Invariant(
                    $$$"""["{{{UserSchema}}}"],"userName":"user{{{index}}}","displayName":"{{{name}}}"}}"""));

        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{BulkSchema}}"],"Operations":[{{string.Join(',', creations)}}]}""");

        var patches = created
            .GetProperty("Operations")
            .EnumerateArray()
            .Select(operation => new Uri(
                Assert.IsType<string>(
                    operation
                        .GetProperty("location")
                        .GetString(),
                    exactMatch: false)).Segments[^1])
            .Select(id => $$$"""{"method":"PATCH","path":"/Users/{{{id}}}","data":{"schemas":"""
                + $$$"""["{{{PatchSchema}}}"],"Operations":["""
                + $$$"""{"op":"replace","path":"nickName","value":"patched"}]}}""");

        return $$"""{"schemas":["{{BulkSchema}}"],"Operations":[{{string.Join(',', patches)}}]}""";
    }

    private static List<ScimHttp2Field> Http2Fields(
        ScimProviderTestHost host
    ) =>
    [
        new(":method", "POST"),
        new(":scheme", "http"),
        new(":authority", host.Address.Authority),
        new(":path", ScimProviderTestHost.BasePath + "/Bulk"),
        new("authorization", "Bearer client"),
        new("content-type", "application/scim+json"),
    ];

    private static async Task<(int Declared, string Received, string End)> DownloadHttp1Async(
        ScimProviderTestHost host,
        string body,
        Func<CancellationToken, Task> resume,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        tcp.ReceiveBufferSize = 4096;
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(
            Encoding.UTF8.GetBytes(
                "POST "
                + ScimProviderTestHost.BasePath
                + "/Bulk HTTP/1.1\r\nHost: local\r\nAuthorization: Bearer client\r\n"
                + "Content-Type: application/scim+json\r\nContent-Length: "
                + Encoding
                    .UTF8
                    .GetByteCount(body)
                    .ToString(CultureInfo.InvariantCulture)
                + "\r\nConnection: close\r\n\r\n"
                + body),
            cancellationToken);

        // WHY: The first bytes prove that the response is under way before the client stops reading.
        var received = new MemoryStream();
        var buffer = new byte[16384];
        received.Write(buffer, 0, await stream.ReadAsync(buffer.AsMemory(0, 512), cancellationToken));
        await resume(cancellationToken);
        var end = "closed";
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
            end = ScimHttp2Exchange.Reset;
        }

        var text = Encoding.UTF8.GetString(received.ToArray());
        var declared = int.Parse(
            text
                .Split("\r\n")
                .Single(line => line.StartsWith("Content-Length: ", StringComparison.Ordinal))[16..],
            CultureInfo.InvariantCulture);

        return (declared, text, end);
    }

    private static async Task<int> PatchedAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => (await host.ReadAsync(
            HttpMethod.Get,
            "/Users?count=1&attributes=userName&filter=" + Uri.EscapeDataString("nickName eq \"patched\""),
            HttpStatusCode.OK,
            cancellationToken))
        .GetProperty("totalResults")
        .GetInt32();

    private static void AssertQuietLog(
        ScimTestLog log
    )
    {
        Assert.DoesNotContain(log.Entries, entry => entry.Message.Contains(Marker, StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, entry => entry.Message.Contains("Bearer", StringComparison.Ordinal));
    }
}
