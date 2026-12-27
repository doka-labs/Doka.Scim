using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly TimeSpan s_retentionScan = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task GetAsyncResult_RemovedResultThatTheHostConceals_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartRetentionHostAsync(
            new ScimAsyncOptions
            {
                Enabled = true,
                WorkerInterval = s_retentionScan,
                RetryDelay = s_promptRetry,
                MaximumRetryDelay = s_promptRetry,
                ConcealRemoved = true,
            },
            cancellationToken);

        var txn = await AcceptAsync("Users", UserBody("concealed"), cancellationToken);
        _authority.CanRun = true;
        await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        await di
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .PurgeAsync(DateTimeOffset.MaxValue, 32, cancellationToken);

        // Act
        using var response = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_PasswordRunsAfterTheSensitiveInputLifetime_CompletesWith409AndStoresNoUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartRetentionHostAsync(
            new ScimAsyncOptions
            {
                Enabled = true,
                WorkerInterval = s_retentionScan,
                RetryDelay = s_promptRetry,
                MaximumRetryDelay = s_promptRetry,
                SensitiveInputLifetime = TimeSpan.FromTicks(1),
            },
            cancellationToken);

        var txn = await AcceptAsync("Users", AtRestUser, cancellationToken);
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(
            "409",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Empty(await UserNamesAsync(cancellationToken));
    }

    private static string UserBody(
        string userName
    ) => $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}"}""";

    private async Task StartRetentionHostAsync(
        ScimAsyncOptions options,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions { Configure = builder => builder.Services.AddSingleton(options) },
            cancellationToken);
    }
}
