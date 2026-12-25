using Doka.Scim.Testing;
using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Testing;

public sealed class ScimTestHostTests
{
    [Fact]
    public async Task StartAsync_TwoHosts_ListenOnDifferentAddresses()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await using var first = await StartEchoHostAsync(cancellationToken);
        await using var second = await StartEchoHostAsync(cancellationToken);

        // Assert
        Assert.NotEqual(first.Client.BaseAddress, second.Client.BaseAddress);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Dispose_RunningBackgroundService_StopsTheServiceBeforeItEnds(
        bool asynchronous
    )
    {
        // Arrange
        var service = new StopRecorder();
        var host = await ScimTestHost.StartAsync(
            services => services.AddHostedService(_ => service),
            _ => { },
            TestContext.Current.CancellationToken);

        // Act
        if (asynchronous)
        {
            await host.DisposeAsync();
        }
        else
        {
            // WHY: The case checks the synchronous path itself.
            // ReSharper disable once MethodHasAsyncOverload
            host.Dispose();
        }

        // Assert
        Assert.True(service.Stopped);
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_DoesNotThrow()
    {
        // Arrange
        var host = await StartEchoHostAsync(TestContext.Current.CancellationToken);
        await host.DisposeAsync();

        // Act
        var failure = await Record.ExceptionAsync(async () => await host.DisposeAsync());

        // Assert
        Assert.Null(failure);
    }

    [Fact]
    public void User_CalledTwice_ReturnsDifferentUserNames()
    {
        // Arrange
        var first = ScimTestRequests.User();

        // Act
        var second = ScimTestRequests.User();

        // Assert
        Assert.NotEqual(
            Assert
                .IsType<JsonNode>(first["userName"], exactMatch: false)
                .GetValue<string>(),
            Assert
                .IsType<JsonNode>(second["userName"], exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task ReadAsync_ResponseHasExpectedStatus_ReturnsTheResponseBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartEchoHostAsync(cancellationToken);
        var fixture = ScimTestRequests.User();
        using var request = ScimTestRequests.Create(HttpMethod.Post, new Uri("/fixture", UriKind.Relative), fixture);
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Act
        var received = await ScimTestRequests.ReadAsync(response, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            Assert
                .IsType<JsonNode>(fixture["userName"], exactMatch: false)
                .GetValue<string>(),
            received
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task ReadAsync_ResponseHasOtherStatus_ThrowsWithoutLeakingTheBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartEchoHostAsync(cancellationToken);
        var fixture = ScimTestRequests.User();
        using var request = ScimTestRequests.Create(HttpMethod.Post, new Uri("/fixture", UriKind.Relative), fixture);
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async ()
            => await ScimTestRequests.ReadAsync(response, HttpStatusCode.Created, cancellationToken));

        // Assert
        Assert.DoesNotContain(
            Assert
                .IsType<JsonNode>(fixture["userName"], exactMatch: false)
                .GetValue<string>(),
            Assert.IsType<InvalidOperationException>(failure)
                .Message,
            StringComparison.Ordinal);
    }

    private static Task<ScimTestHost> StartEchoHostAsync(
        CancellationToken cancellationToken
    ) => ScimTestHost.StartAsync(
        _ => { },
        app => app.MapPost("/fixture", (JsonElement body) => body),
        cancellationToken);

    /// <summary>Records whether the host stopped the service.</summary>
    private sealed class StopRecorder : IHostedService
    {
        internal bool Stopped { get; private set; }

        public Task StartAsync(
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task StopAsync(
            CancellationToken cancellationToken
        )
        {
            Stopped = true;

            return Task.CompletedTask;
        }
    }
}
