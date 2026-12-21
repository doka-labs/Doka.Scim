using Doka.Scim.Testing;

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
}
