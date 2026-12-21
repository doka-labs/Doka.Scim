namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task PostUser_AsyncEnabledAndBindingSelectsRequestMode_AcceptsTheRequestAsynchronously()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithAsyncEnabledAsync(true, cancellationToken);

        // Act
        using var create = await PostSwitchedOffUserAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, create.StatusCode);
        Assert.True(create.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostUser_AsyncSwitchedOffAndBindingSelectsRequestMode_ExecutesTheRequestSynchronously()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithAsyncEnabledAsync(false, cancellationToken);

        // Act
        using var create = await PostSwitchedOffUserAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.False(create.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task GetServiceProviderConfig_AsyncEnabledAndBindingSelectsRequestMode_PublishesRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithAsyncEnabledAsync(true, cancellationToken);

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            InheritedConfigPath,
            new AsyncSend { Actor = "mode-request" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        Assert.Equal("request", await AsyncRequestModeAsync(discovery, cancellationToken));
    }

    [Fact]
    public async Task GetServiceProviderConfig_AsyncSwitchedOffAndBindingSelectsRequestMode_PublishesNone()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithAsyncEnabledAsync(false, cancellationToken);

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            InheritedConfigPath,
            new AsyncSend { Actor = "mode-request" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        Assert.Equal("none", await AsyncRequestModeAsync(discovery, cancellationToken));
    }

    private Task<HttpResponseMessage> PostSwitchedOffUserAsync(
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        "Users",
        new AsyncSend("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"switched-off"}""")
        {
            Async = true,
            Actor = "mode-request",
            Wait = 0,
        },
        cancellationToken);

    private async Task RestartWithAsyncEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(new AsyncHostOptions { AsyncEnabled = enabled }, cancellationToken);
    }
}
