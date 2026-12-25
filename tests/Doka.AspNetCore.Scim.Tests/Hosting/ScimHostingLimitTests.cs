using System.IO;
using System.Net.Sockets;
using Doka.AspNetCore.Scim.Hosting;
using Doka.Scim.Protocol.Admission;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimHostingLimitTests
{
    [Fact]
    public async Task UseScimKestrelHosting_DefaultConfiguration_SuppliesTheDocumentedNativeLimits()
    {
        // Arrange
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel()
            .UseScimKestrelHosting();

        // Act
        await using var app = builder.Build();
        var limits = app.Services.GetRequiredService<ScimKestrelLimits>();

        // Assert
        Assert.Equal(8192, limits.RequestLineBytes);
        Assert.Equal(32768, limits.TotalHeaderBytes);
        Assert.Equal(100, limits.HeaderFields);
        Assert.Equal(TimeSpan.FromSeconds(30), limits.HeaderReception);
        Assert.Equal(
            240,
            Assert.IsType<MinDataRate>(limits.IncomingRate, exactMatch: false)
                .BytesPerSecond);

        Assert.Equal(TimeSpan.FromSeconds(5), limits.IncomingRate.GracePeriod);
        Assert.Equal(
            240,
            Assert.IsType<MinDataRate>(limits.OutgoingRate, exactMatch: false)
                .BytesPerSecond);

        Assert.Equal(TimeSpan.FromSeconds(5), limits.OutgoingRate.GracePeriod);
    }

    [Fact]
    public async Task UseScimKestrelHosting_ResponseRateSwitchedOffByTheHost_StaysSwitchedOff()
    {
        // Arrange
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel()
            .UseScimKestrelHosting(kestrel => kestrel.MinResponseDataRate = null);

        // Act
        await using var app = builder.Build();
        var limits = app.Services.GetRequiredService<ScimKestrelLimits>();

        // Assert
        Assert.Null(limits.OutgoingRate);
        Assert.NotNull(limits.IncomingRate);
    }

    [Fact]
    public async Task UseScimKestrelHosting_KestrelSectionNamesAHeaderTimeoutAndReloads_KeepsTheLimitSetInCode()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder.Configuration["Kestrel:Limits:RequestHeadersTimeout"] = "00:00:01";
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0")
            .UseScimKestrelHosting(kestrel => kestrel.RequestHeadersTimeout = TimeSpan.FromSeconds(20));

        await using var app = builder.Build();
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);

        // Act
        builder.Configuration["Kestrel:Limits:RequestHeadersTimeout"] = "00:00:02";
        ((IConfigurationRoot)app.Configuration).Reload();

        // Assert
        Assert.Equal(
            TimeSpan.FromSeconds(20),
            app.Services.GetRequiredService<IOptions<KestrelServerOptions>>()
                .Value.Limits.RequestHeadersTimeout);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task GetUsers_EncodedTargetWithinTheLimit_ReachesTheRoute(
        int major
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var calls = new RouteCalls();
        await using var app = await StartTargetLimitHostAsync(major, calls, cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = CreateExactVersionClient(app, major);

        // Act
        using var accepted = await client.GetAsync("/scim/Users?q=%2F", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(1, calls.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task GetUsers_EncodedTargetAboveTheLimit_Returns414NoStoreBeforeTheRoute(
        int major
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var calls = new RouteCalls();
        await using var app = await StartTargetLimitHostAsync(major, calls, cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = CreateExactVersionClient(app, major);

        // Act
        using var rejected = await client.GetAsync("/scim/Users?q=%2F%2F", cancellationToken);

        // Assert
        Assert.Equal(major, rejected.Version.Major);
        Assert.Equal(HttpStatusCode.RequestUriTooLong, rejected.StatusCode);
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(rejected.Headers.CacheControl, exactMatch: false)
                .NoStore);

        Assert.Equal(0, calls.Count);
    }

    [Fact]
    public async Task UseScimKestrelHosting_HostConfiguredHeaderLimits_PreservesThem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await using var app = await StartHeaderLimitHostAsync(new RouteCalls(), cancellationToken);
        await using var running = app.StopWhenDisposed();
        var limits = app.Services.GetRequiredService<ScimKestrelLimits>();

        // Assert
        Assert.Equal(4, limits.HeaderFields);
        Assert.Equal(1024, limits.TotalHeaderBytes);
    }

    [Fact]
    public async Task GetUsers_MoreHeaderFieldsThanTheHostLimit_Returns431BeforeTheRoute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var calls = new RouteCalls();
        await using var app = await StartHeaderLimitHostAsync(calls, cancellationToken);
        await using var running = app.StopWhenDisposed();
        var endpoint = new Uri(app.Urls.Single());

        // Act
        var statusLine = await SendHeadersAsync(
            endpoint,
            "X-A: a\r\nX-B: a\r\nX-C: a\r\nX-D: a\r\n",
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 431", statusLine, StringComparison.Ordinal);
        Assert.Equal(0, calls.Count);
    }

    [Fact]
    public async Task GetUsers_HeaderBytesAboveTheHostLimit_Returns431BeforeTheRoute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var calls = new RouteCalls();
        await using var app = await StartHeaderLimitHostAsync(calls, cancellationToken);
        await using var running = app.StopWhenDisposed();
        var endpoint = new Uri(app.Urls.Single());

        // Act
        var statusLine = await SendHeadersAsync(
            endpoint,
            "X-Extra: " + new string('x', 1024) + "\r\n",
            cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 431", statusLine, StringComparison.Ordinal);
        Assert.Equal(0, calls.Count);
    }

    [Fact]
    public async Task GetUsers_HeadersNotCompletedWithinTheReceptionTimeout_Returns408BeforeTheRoute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel(k => k.Listen(IPAddress.Loopback, 0))
            .UseScimKestrelHosting(limits => limits.RequestHeadersTimeout = TimeSpan.FromSeconds(1));

        await using var app = builder.Build();
        var calls = new RouteCalls();
        app.MapGet("/scim/Users", calls.Answer);
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        var address = new Uri(app.Urls.Single());
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(address.Host, address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);

        // Act
        await stream.WriteAsync("GET /scim/Users HTTP/1.1\r\nHost: local\r\nX-Wait: "u8.ToArray(), cancellationToken);
        var status = await reader.ReadLineAsync(cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408", status, StringComparison.Ordinal);
        Assert.Equal(0, calls.Count);
    }

    [Fact]
    public async Task WriteAsync_BudgetExpiresBeforeCleanupCompletes_HoldsTheLeaseUntilCleanupThenRejects503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        await using var provider = CreateBudgetProvider(clock);
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 1 }, TimeProvider.System);
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var pending = RunWriteUnderLeaseAsync(provider, admission, stopping, cleanup, cancellationToken);
        await clock.PendingAsync(TimeSpan.FromSeconds(5), cancellationToken);
        clock.Jump(TimeSpan.FromSeconds(5));
        await stopping.Task.WaitAsync(cancellationToken);
        var leaseDuringCleanup = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        cleanup.SetResult();
        var failureFailure = await Record.ExceptionAsync(() => pending);
        await using var leaseAfterCleanup = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Null(leaseDuringCleanup);
        Assert.Equal(503, failure.Status);
        Assert.NotNull(leaseAfterCleanup);
    }

    [Fact]
    public async Task ReadAsync_ResultArrivesAfterTheReadDeadline_Rejects503WithoutScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        await using var provider = CreateBudgetProvider(clock);

        // Act
        var failureFailure = await Record.ExceptionAsync(() => ScimOperationBudget.ReadAsync(
            provider,
            _ =>
            {
                clock.Advance(2);
                return Task.FromResult("partial");
            },
            cancellationToken));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
    }

    [Fact]
    public async Task WriteAsync_WriteConfirmedAfterItsDeadline_ReturnsTheConfirmedResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        await using var provider = CreateBudgetProvider(clock);

        // Act
        var committed = await ScimOperationBudget.WriteAsync(
            provider,
            _ =>
            {
                clock.Advance(6);
                return Task.FromResult(true);
            },
            cancellationToken);

        // Assert
        Assert.True(committed);
    }

    [Fact]
    public async Task WriteAsync_WriteCancelledAfterItsDeadline_Rejects503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        await using var provider = CreateBudgetProvider(clock);

        // Act
        var failureFailure = await Record.ExceptionAsync(() => ScimOperationBudget.WriteAsync<bool>(
            provider,
            _ =>
            {
                clock.Advance(6);
                throw new OperationCanceledException();
            },
            cancellationToken));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
    }

    private static async Task<WebApplication> StartTargetLimitHostAsync(
        int major,
        RouteCalls calls,
        CancellationToken cancellationToken
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder.WebHost.ConfigureKestrel(k => k.Listen(
            IPAddress.Loopback,
            0,
            listen => listen.Protocols = major == 1
                ? HttpProtocols.Http1
                : HttpProtocols.Http2));

        builder.WebHost.UseScimKestrelHosting();
        builder.Services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = 17 });
        var app = builder.Build();
        app
            .MapGroup("/scim")
            .WithScimRequestTargetLimit()
            .MapGet("/Users", calls.Answer);

        await app.StartAsync(cancellationToken);

        return app;
    }

    private static HttpClient CreateExactVersionClient(
        WebApplication app,
        int major
    )
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.BaseAddress = new Uri(app.Urls.Single());
        client.DefaultRequestVersion = new Version(
            major,
            major == 1
                ? 1
                : 0);

        client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

        return client;
    }

    private static async Task<WebApplication> StartHeaderLimitHostAsync(
        RouteCalls calls,
        CancellationToken cancellationToken
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel(options =>
            {
                options.Listen(IPAddress.Loopback, 0);
                options.Limits.MaxRequestHeaderCount = 4;
                options.Limits.MaxRequestHeadersTotalSize = 1024;
            })
            .UseScimKestrelHosting();

        var app = builder.Build();
        app
            .MapGroup("/scim")
            .WithScimRequestTargetLimit()
            .MapGet("/Users", calls.Answer);

        await app.StartAsync(cancellationToken);

        return app;
    }

    private static ServiceProvider CreateBudgetProvider(
        TimeProvider clock
    )
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddSingleton(
            new ScimOperationBudgetOptions
            {
                Read = TimeSpan.FromSeconds(1),
                Write = TimeSpan.FromSeconds(5),
            });

        return services.BuildServiceProvider();
    }

    private static async Task RunWriteUnderLeaseAsync(
        IServiceProvider provider,
        ScimLocalAdmission admission,
        TaskCompletionSource stopping,
        TaskCompletionSource cleanup,
        CancellationToken cancellationToken
    )
    {
        await using var active = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await ScimOperationBudget.WriteAsync(
            provider,
            async budgetCancellationToken =>
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, budgetCancellationToken);
                    return false;
                }
                finally
                {
                    stopping.SetResult();
                    await cleanup.Task;
                }
            },
            cancellationToken);
    }

    private static async Task<string> SendHeadersAsync(
        Uri endpoint,
        string fields,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes("GET /scim/Users HTTP/1.1\r\nHost: local\r\n" + fields + "\r\n"),
            cancellationToken);

        using var reader = new StreamReader(stream, Encoding.ASCII);

        return await reader.ReadLineAsync(cancellationToken) ?? string.Empty;
    }

    private sealed class RouteCalls
    {
        private int _count;
        internal int Count => Volatile.Read(ref _count);

        internal string Answer()
        {
            Interlocked.Increment(ref _count);
            return "ok";
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long GetTimestamp() => _ticks;

        internal void Advance(
            int seconds
        ) => _ticks += seconds * TimestampFrequency;
    }
}
