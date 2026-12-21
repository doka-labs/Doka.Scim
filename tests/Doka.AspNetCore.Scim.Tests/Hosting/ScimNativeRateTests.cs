using System.IO;
using System.Net.Sockets;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimNativeRateTests
{
    [Fact]
    public async Task PostUsers_BodySlowerThanTheMinimumDataRate_Returns408WithoutCompletingTheRoute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel(k => k.Listen(IPAddress.Loopback, 0))
            .UseScimKestrelHosting(limits
                => limits.MinRequestBodyDataRate = new MinDataRate(8192, TimeSpan.FromSeconds(2)));

        await using var app = builder.Build();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = 0;
        app.MapPost(
            "/scim/Users",
            async http =>
            {
                entered.SetResult();
                await http.Request.Body.CopyToAsync(Stream.Null, http.RequestAborted);
                Interlocked.Increment(ref completed);
            });

        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        var address = new Uri(app.Urls.Single());
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(address.Host, address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);

        // Act
        await stream.WriteAsync(
            "POST /scim/Users HTTP/1.1\r\nHost: local\r\nContent-Length: 100000\r\n\r\nx"u8.ToArray(),
            cancellationToken);

        await entered.Task.WaitAsync(cancellationToken);
        var status = await reader.ReadLineAsync(cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 408", status, StringComparison.Ordinal);
        Assert.Equal(0, completed);
    }

    [Fact]
    public async Task GetUsers_ClientReadsSlowerThanTheMinimumResponseRate_AbortsTheActiveResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        using var rateLog = new ResponseRateLog();
        builder
            .Logging
            .ClearProviders()
            .AddProvider(rateLog)
            .AddFilter("Microsoft.AspNetCore.Server.Kestrel.BadRequests", LogLevel.Debug);

        builder
            .WebHost
            .UseKestrel(k => k.Listen(IPAddress.Loopback, 0))
            .UseScimKestrelHosting(limits =>
            {
                limits.MinResponseDataRate = new MinDataRate(1000000, TimeSpan.FromSeconds(2));
                limits.MaxResponseBufferSize = 4096;
            });

        await using var app = builder.Build();
        var served =
            new TaskCompletionSource<(string Connection, string Trace)>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.MapGet(
            "/scim/Users",
            async http =>
            {
                var requestCancellationToken = http.RequestAborted;
                await using var registration = requestCancellationToken.Register(() => aborted.TrySetResult());
                served.SetResult((http.Connection.Id, http.TraceIdentifier));
                var chunk = new byte[65536];
                try
                {
                    for (var i = 0; i < 512; i++)
                    {
                        await http.Response.Body.WriteAsync(chunk, requestCancellationToken);
                        requestCancellationToken.ThrowIfCancellationRequested();
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException)
                {
                    // WHY: Transport writes can finish before Kestrel dispatches RequestAborted.
                }

                await aborted.Task.WaitAsync(cancellationToken);
            });

        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        var address = new Uri(app.Urls.Single());
        using var tcp = new TcpClient();
        tcp.ReceiveBufferSize = 4096;
        await tcp.ConnectAsync(address.Host, address.Port, cancellationToken);
        await using var stream = tcp.GetStream();

        // Act
        await stream.WriteAsync("GET /scim/Users HTTP/1.1\r\nHost: local\r\n\r\n"u8.ToArray(), cancellationToken);
        var timedOutRequest = await rateLog.Observation.Task.WaitAsync(cancellationToken);
        var servedRequest = await served.Task.WaitAsync(cancellationToken);
        await aborted.Task.WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(servedRequest, timedOutRequest);
    }

    private sealed class ResponseRateLog : ILoggerProvider, ILogger
    {
        internal TaskCompletionSource<(string Connection, string Trace)> Observation { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsEnabled(
            LogLevel logLevel
        ) => logLevel == LogLevel.Debug;

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (eventId is not { Id: 28, Name: "ResponseMinimumDataRateNotSatisfied" }
                || state is not IReadOnlyList<KeyValuePair<string, object?>> values)
            {
                return;
            }

            if (values.FirstOrDefault(pair => pair.Key == "ConnectionId")
                    .Value is string connection
                && values.FirstOrDefault(pair => pair.Key == "TraceIdentifier")
                    .Value is string trace)
            {
                Observation.TrySetResult((connection, trace));
            }
        }

        public ILogger CreateLogger(
            string categoryName
        ) => this;

        public void Dispose() { }
    }
}
