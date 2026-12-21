using System.Globalization;
using System.IO;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

// WHY: Each stalled request declares a longer body than it sends, so only the native minimum body data rate can
// end it. The bound lies far below the provider's own 300-second reception budget, so an ignored rate fails.
public sealed class ScimSlowBodyTests
{
    private const string Marker = "slow-body-marker";

    // WHY: Since ASP.NET Core 10.0.16 Kestrel enforces the minimum body data rate per HTTP/2 stream and resets only
    // the slow stream with INTERNAL_ERROR; earlier versions could let a slow stream hide behind faster ones.
    // https://github.com/dotnet/announcements/issues/540
    private const string StreamReset = "RST_STREAM 2";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const string ErrorSchema = "urn:ietf:params:scim:api:messages:2.0:Error";

    public static TheoryData<string, string, string> EntryPoints() => new()
    {
        { "POST", "/Users", $$"""{"schemas":["{{UserSchema}}"],"userName":"{{Marker}}" """ },
        { "PUT", "/Users/{id}", $$"""{"schemas":["{{UserSchema}}"],"userName":"{{Marker}}" """ },
        {
            "PATCH", "/Users/{id}",
            $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace","path":"userName","value":"{{Marker}}" """
        },
        {
            "POST", "/Users/.search", $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName eq \"{{Marker}}\"" """
        },
        { "POST", "/.search", $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName eq \"{{Marker}}\"" """ },
        { "POST", "/Groups", $$"""{"schemas":["{{GroupSchema}}"],"displayName":"{{Marker}}" """ },
        {
            "POST", "/Bulk",
            $$$"""{"schemas":["{{{BulkSchema}}}"],"Operations":[{"method":"POST","path":"/Users","bulkId":"a","data":"""
            + $$$"""{"schemas":["{{{UserSchema}}}"],"userName":"{{{Marker}}}"}}"""
        },
    };

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Send_Http1BodySlowerThanTheMinimumRate_Returns408WithAScimErrorAndWithoutEffect(
        string method,
        string path,
        string partialBody
    )
    {
        // Arrange
        var log = new ScimTestLog();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken, log);
        var id = await ExistingAsync(host, cancellationToken);

        // Act
        var response = await SendHttp1Async(
            host,
            Head(method, path.Replace("{id}", id, StringComparison.Ordinal), close: true) + partialBody,
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408 Request Timeout\r\n", response, StringComparison.Ordinal);
        Assert.Contains("\r\nContent-Type: application/scim+json", response, StringComparison.Ordinal);
        using var error = JsonDocument.Parse(response[(response.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]);
        Assert.Equal(
            ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "408",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.DoesNotContain("Bearer", response, StringComparison.Ordinal);
        await AssertNoEffectAsync(host, log, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Send_Http2BodySlowerThanTheMinimumRate_ResetsTheStreamWithoutEffect(
        string method,
        string path,
        string partialBody
    )
    {
        // Arrange
        var log = new ScimTestLog();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken, log);
        var id = await ExistingAsync(host, cancellationToken);

        // Act
        var outcome = await ScimHttp2Exchange.SendAsync(
            host.Address,
            Http2Fields(host, method, path.Replace("{id}", id, StringComparison.Ordinal)),
            partialBody,
            null,
            cancellationToken,
            completeBody: false);

        // Assert
        Assert.Equal(StreamReset, outcome);
        await AssertNoEffectAsync(host, log, cancellationToken);
    }

    [Fact]
    public async Task PutMe_Http1BodySlowerThanTheMinimumRate_Returns408AtThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = new Subject();
        await using var host = await StartAsync(
            HttpProtocols.Http1,
            cancellationToken,
            configureServices: services => services.AddSingleton<IScimMeResolver>(subject));

        subject.ResourceId = await ExistingAsync(host, cancellationToken);

        // Act
        var response = await SendHttp1Async(
            host,
            Head("PUT", "/Me", close: true) + UserBody(Marker)[..20],
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408 Request Timeout\r\n", response, StringComparison.Ordinal);
        Assert.Contains(
            "\r\nLocation: " + ScimProviderTestPolicy.ServiceBase.AbsoluteUri + "/Users/" + subject.ResourceId + "\r\n",
            response,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostUsers_Http1CompleteBodyUnderTheRateLimit_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var body = UserBody("complete-http1");

        // Act
        var response = await SendHttp1Async(
            host,
            Head("POST", "/Users", close: true, Length(body)) + body,
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "complete-http1", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2CompleteBodyUnderTheRateLimit_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var body = UserBody("complete-http2");

        // Act
        var status = await ScimHttp2Exchange.SendAsync(
            host.Address,
            Http2Fields(host, "POST", "/Users", Length(body)),
            body,
            null,
            cancellationToken);

        // Assert
        Assert.Equal("201", status);
        Assert.Equal(1, await CountAsync(host, "complete-http2", cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http1SlowBodyAfterACompletedRequest_KeepsTheEarlierUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http1, cancellationToken);
        var earlier = UserBody("earlier-http1");

        // Act
        var response = await SendHttp1Async(
            host,
            Head("POST", "/Users", close: false, Length(earlier))
            + earlier
            + Head("POST", "/Users", close: true)
            + UserBody(Marker)[..20],
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 201 ", response, StringComparison.Ordinal);
        Assert.Contains("HTTP/1.1 408 Request Timeout\r\n", response, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(host, "earlier-http1", cancellationToken));
        Assert.Equal(0, await CountAsync(host, Marker, cancellationToken));
    }

    [Fact]
    public async Task PostUsers_Http2SlowBodyOnAnotherStream_KeepsTheEarlierUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(HttpProtocols.Http2, cancellationToken);
        var earlier = UserBody("earlier-http2");

        // Act
        var (first, second) = await ScimHttp2Exchange.CompleteThenStallAsync(
            host.Address,
            Http2Fields(host, "POST", "/Users", Length(earlier)),
            earlier,
            Http2Fields(host, "POST", "/Users"),
            UserBody(Marker)[..20],
            cancellationToken);

        // Assert
        Assert.Equal("201", first);
        Assert.Equal(StreamReset, second);
        Assert.Equal(1, await CountAsync(host, "earlier-http2", cancellationToken));
        Assert.Equal(0, await CountAsync(host, Marker, cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        HttpProtocols protocols,
        CancellationToken cancellationToken,
        ScimTestLog? log = null,
        Action<IServiceCollection>? configureServices = null
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            KestrelLimits =
                limits => limits.MinRequestBodyDataRate = new MinDataRate(8192, TimeSpan.FromSeconds(2)),
            Protocols = protocols,
            Log = log,
            ConfigureServices = configureServices,
        },
        cancellationToken);

    private static async Task<string> ExistingAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.CreateUserAsync("existing", cancellationToken))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);

    private static string UserBody(
        string userName
    ) => $$"""{"schemas":["{{UserSchema}}"],"userName":"{{userName}}"}""";

    private static int Length(
        string body
    ) => Encoding.UTF8.GetByteCount(body);

    private static string Head(
        string method,
        string path,
        bool close,
        int length = 100000
    ) => method
        + " "
        + ScimProviderTestHost.BasePath
        + path
        + " HTTP/1.1\r\nHost: local\r\n"
        + "Authorization: Bearer client\r\nContent-Type: application/scim+json\r\n"
        + "Content-Length: "
        + length.ToString(CultureInfo.InvariantCulture)
        + "\r\n"
        + (close
            ? "Connection: close\r\n"
            : string.Empty)
        + "\r\n";

    private static List<ScimHttp2Field> Http2Fields(
        ScimProviderTestHost host,
        string method,
        string path,
        int length = 100000
    ) =>
    [
        new(":method", method),
        new(":scheme", "http"),
        new(":authority", host.Address.Authority),
        new(":path", ScimProviderTestHost.BasePath + path),
        new("authorization", "Bearer client"),
        new("content-type", "application/scim+json"),
        new("content-length", length.ToString(CultureInfo.InvariantCulture)),
    ];

    private static async Task<string> SendHttp1Async(
        ScimProviderTestHost host,
        string request,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(request), cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static async Task AssertNoEffectAsync(
        ScimProviderTestHost host,
        ScimTestLog log,
        CancellationToken cancellationToken
    )
    {
        var users = await host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken);
        var groups = await host.ReadAsync(HttpMethod.Get, "/Groups", HttpStatusCode.OK, cancellationToken);
        Assert.Equal(
            "existing",
            Assert
                .Single(
                    users
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            0,
            groups
                .GetProperty("totalResults")
                .GetInt32());

        Assert.DoesNotContain(log.Entries, entry => entry.Message.Contains(Marker, StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, entry => entry.Message.Contains("Bearer", StringComparison.Ordinal));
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

    private sealed class Subject : IScimMeResolver
    {
        internal string? ResourceId { get; set; }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                ScimIdentityResourceTypes.User,
                ResourceId));
    }
}
