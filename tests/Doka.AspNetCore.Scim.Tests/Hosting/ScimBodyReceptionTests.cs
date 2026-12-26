using System.IO;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimBodyReceptionTests
{
    private const string Marker = "reception-marker";
    private const string NotReceived = "The request body was not received within the configured time.";
    private const string NotDecoded = "The received request could not be decoded within the configured time.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";

    // WHY: Leading whitespace keeps the body valid JSON, and the case ends long before the body is complete. The clock
    // moves by a part of the window with each byte, so only a window over the whole reception can end the request.
    private const int TrickledLength = 4096;
    private const int BytesWithinTheWindow = 8;

    private static readonly TimeSpan s_window = new ScimRequestBodyOptions().MaximumReceptionTime;

    private static readonly string[] s_entryPoints =
    [
        "POST /Users", "PUT /Users/{id}", "PATCH /Users/{id}", "POST /Users/.search", "POST /.search",
        "POST /Groups", "POST /Bulk",
    ];

    // WHY: A plain body takes six readings of the reception clock: the start, one before and after each read
    // including the final empty read, and one after decoding. The body is recognized as complete after reading 3.
    public static MatrixTheoryData<string, int> NotReceivedInTime() => new(s_entryPoints, [2, 3]);

    public static MatrixTheoryData<string, int> ReceivedButNotDecodedInTime() => new(s_entryPoints, [4, 6]);

    public static TheoryData<string> Entries() => [.. s_entryPoints];

    [Theory]
    [MemberData(nameof(NotReceivedInTime))]
    public async Task Send_WindowExpiresBeforeTheBodyIsComplete_Returns408WithoutEffect(
        string entry,
        int expireAt
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimReceptionClock();
        await using var host = await StartAsync(cancellationToken, clock: clock);
        var id = await ExistingAsync(host, cancellationToken);
        clock.Arm(expireAt);

        // Act
        using var response = await SendAsync(host, entry, id, cancellationToken);

        // Assert
        await AssertErrorAsync(response, HttpStatusCode.RequestTimeout, NotReceived, cancellationToken);
        await AssertNoEffectAsync(host, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(ReceivedButNotDecodedInTime))]
    public async Task Send_WindowExpiresAfterTheBodyIsComplete_Returns503WithoutEffect(
        string entry,
        int expireAt
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimReceptionClock();
        await using var host = await StartAsync(cancellationToken, clock: clock);
        var id = await ExistingAsync(host, cancellationToken);
        clock.Arm(expireAt);

        // Act
        using var response = await SendAsync(host, entry, id, cancellationToken);

        // Assert
        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, NotDecoded, cancellationToken);
        await AssertNoEffectAsync(host, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_WindowExpiresOnlyAfterItsLastReading_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimReceptionClock();
        await using var host = await StartAsync(cancellationToken, clock: clock);
        var id = await ExistingAsync(host, cancellationToken);
        clock.Arm(7);

        // Act
        using var response = await SendAsync(host, entry, id, cancellationToken);

        // Assert
        Assert.True(response.IsSuccessStatusCode, $"{entry} returned {(int)response.StatusCode}.");
        Assert.Equal(6, clock.Readings);
    }

    [Fact]
    public async Task PostUsers_BodyCompleteAfter299SecondsOfTheDefaultWindow_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimReceptionClock();
        await using var host = await StartAsync(cancellationToken, clock: clock);
        clock.Arm(2, 299);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, Body("POST /Users"));

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_BodyTrickledBeyondTheWindow_Returns408WithoutEffect(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        await using var host = await StartAsync(cancellationToken, clock: clock);
        var id = await ExistingAsync(host, cancellationToken);
        var (method, path) = Split(entry, id);
        var body = Encoding.UTF8.GetBytes(
            Body(entry)
                .PadLeft(TrickledLength));

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();

        // Act
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Head(method, path, body.Length)), cancellationToken);
        var reading = ReadAllAsync(stream, cancellationToken);
        await clock.PendingAsync(s_window, cancellationToken);
        foreach (var value in body
            .AsMemory(0, BytesWithinTheWindow)
            .ToArray())
        {
            await stream.WriteAsync(new[] { value }, cancellationToken);
            clock.Jump(s_window / BytesWithinTheWindow);
        }

        var response = await reading;

        // Assert
        Assert.StartsWith("HTTP/1.1 408 ", response, StringComparison.Ordinal);
        Assert.Contains(NotReceived, response, StringComparison.Ordinal);
        Assert.DoesNotContain("scimType", response, StringComparison.Ordinal);
        await AssertNoEffectAsync(host, cancellationToken);
    }

    [Fact]
    public async Task PostUsers_NoBodyByteArrives_Returns408AfterTheWindow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        await using var host = await StartAsync(cancellationToken, clock: clock);
        await ExistingAsync(host, cancellationToken);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();

        // Act
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Head("POST", "/Users", 100)), cancellationToken);
        await clock.PendingAsync(s_window, cancellationToken);
        clock.Jump(s_window);
        var response = await ReadAllAsync(stream, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408 ", response, StringComparison.Ordinal);
        Assert.Contains(NotReceived, response, StringComparison.Ordinal);
        await AssertNoEffectAsync(host, cancellationToken);
    }

    [Fact]
    public async Task PostUsers_ProcessingOutlastsTheWindowAfterCompleteReception_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var processing = new SlowCommands(clock);
        await using var host = await StartAsync(cancellationToken, clock: clock, interceptor: processing);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, Body("POST /Users"));

        // Assert
        Assert.True(processing.Outlasted);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // WHY: The native minimum body rate would otherwise end a trickled body first; the provider's own window is
    // the one under test.
    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken,
        TimeProvider? clock = null,
        IInterceptor? interceptor = null,
        HttpProtocols protocols = HttpProtocols.Http1
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            KestrelLimits = limits => limits.MinRequestBodyDataRate = null,
            Protocols = protocols,
            DeliveryProfile = new ScimDeliveryProfile(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                "downstream",
                "identity",
                1,
                ScimIdentityResourceTypes.User,
                [new ScimFilterPath(null, "userName", null)]),
            Interceptors = interceptor is null
                ? []
                : [interceptor],
            ConfigureServices = services =>
            {
                if (clock is not null)
                {
                    services.AddSingleton(clock);
                }
            },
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

    private static (string Method, string Path) Split(
        string entry,
        string id
    )
    {
        var parts = entry.Split(' ');

        return (parts[0], parts[1]
            .Replace("{id}", id, StringComparison.Ordinal));
    }

    private static string Body(
        string entry
    ) => entry switch
    {
        "POST /Users" or "PUT /Users/{id}" => $$"""{"schemas":["{{UserSchema}}"],"userName":"{{Marker}}"}""",
        "PATCH /Users/{id}" => $$"""{"schemas":["{{PatchSchema}}"],"Operations":["""
            + $$"""{"op":"replace","path":"userName","value":"{{Marker}}"}]}""",
        "POST /Groups" => $$"""{"schemas":["{{GroupSchema}}"],"displayName":"{{Marker}}"}""",
        "POST /Bulk" =>
            $$$"""{"schemas":["{{{BulkSchema}}}"],"Operations":[{"method":"POST","path":"/Users","bulkId":"a","data":"""
            + $$$"""{"schemas":["{{{UserSchema}}}"],"userName":"{{{Marker}}}"}}]}""",
        _ => $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName eq \"{{Marker}}\""}""",
    };

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string entry,
        string id,
        CancellationToken cancellationToken
    )
    {
        var (method, path) = Split(entry, id);
        return await host.SendAsync(new HttpMethod(method), path, cancellationToken, Body(entry));
    }

    private static string Head(
        string method,
        string path,
        int length
    ) => method
        + " "
        + ScimProviderTestHost.BasePath
        + path
        + " HTTP/1.1\r\nHost: local\r\n"
        + "Authorization: Bearer client\r\nContent-Type: application/scim+json\r\n"
        + "Content-Length: "
        + length.ToString(CultureInfo.InvariantCulture)
        + "\r\nConnection: close\r\n\r\n";

    private static async Task<string> ReadAllAsync(
        NetworkStream stream,
        CancellationToken cancellationToken
    )
    {
        var received = new MemoryStream();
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
            // WHY: The server answers and closes while the client still trickles body bytes; the reset those
            // late bytes provoke must not discard the answer that was already read.
        }

        return Encoding.UTF8.GetString(received.ToArray());
    }

    private static async Task AssertErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string detail,
        CancellationToken cancellationToken
    )
    {
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(
            ((int)status).ToString(CultureInfo.InvariantCulture),
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            detail,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    private static async Task AssertNoEffectAsync(
        ScimProviderTestHost host,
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

        // WHY: Each of these cases stores one user before the refused request, which journals and stages it once.
        Assert.Equal(1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(1, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    private sealed class SlowCommands : DbCommandInterceptor
    {
        private readonly ScimJumpClock _clock;
        private volatile bool _outlasted;

        internal SlowCommands(
            ScimJumpClock clock
        )
        {
            _clock = clock;
        }

        internal bool Outlasted => _outlasted;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command
                .Parameters
                .Cast<DbParameter>()
                .Any(parameter => parameter.Value is string text && text.Contains(Marker, StringComparison.Ordinal)))
            {
                _clock.Jump(2 * s_window);
                _outlasted = true;
            }

            return ValueTask.FromResult(result);
        }
    }
}
