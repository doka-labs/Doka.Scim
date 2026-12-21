using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string CapacityUnconfirmed = "The SCIM operation capacity could not be confirmed.";

    private const string AsyncUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"deferred"}
        """;

    [Theory]
    [InlineData(ScimFailingAdmission.NotDatabase)]
    [InlineData(ScimFailingAdmission.Database)]
    public async Task AsyncResult_CoordinatorFails_Returns503AndIsReadAfterRecovery(
        string failure
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Arrange
        var (coordinator, _) = await RestartWithFailingAdmissionAsync(cancellationToken);
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AsyncUser) { Async = true },
            cancellationToken);

        var target = "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single();

        _ = await ResultAsync(target, cancellationToken);
        coordinator.Fail(() => ScimFailingAdmission.Failure(failure));

        // Act
        using var refused = await SendAsync(HttpMethod.Get, target, cancellationToken);
        using var error = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(cancellationToken));

        coordinator.Recover();
        using var read = await SendAsync(HttpMethod.Get, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(
            CapacityUnconfirmed,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Theory]
    [InlineData(ScimFailingAdmission.NotDatabase)]
    [InlineData(ScimFailingAdmission.Database)]
    public async Task Worker_CoordinatorFails_TakesNoWorkLogsTheScanAndResumesAfterRecovery(
        string failure
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, log) = await RestartWithFailingAdmissionAsync(cancellationToken);
        coordinator.Fail(() => ScimFailingAdmission.Failure(failure), true);
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AsyncUser) { Async = true },
            cancellationToken);

        var target = "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single();

        // Act
        // WHY: Two refused scans after the acceptance prove that the worker came back at its next interval.
        await coordinator
            .RefusedAsync(2)
            .WaitAsync(cancellationToken);

        using var pending = await SendAsync(HttpMethod.Get, target, cancellationToken);
        var usersWhileFailing = await AsyncUsersAsync(cancellationToken);
        var scanFailures = log.Entries.Count(entry => entry is { Level: LogLevel.Error, EventId: 1 }
            && entry.Category.EndsWith("ScimAsyncWorker", StringComparison.Ordinal));

        coordinator.Recover();
        _ = await ResultAsync(target, cancellationToken);
        var usersAfterRecovery = await AsyncUsersAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Equal(0, usersWhileFailing);
        Assert.True(scanFailures >= 1, "The worker did not log its failed scan.");
        Assert.Equal(1, usersAfterRecovery);
    }

    private async Task<int> AsyncUsersAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimUser>()
            .CountAsync(cancellationToken);
    }

    /// <summary>
    /// Starts the host again with a coordinator of its own that the case makes fail, and with its log.
    /// </summary>
    private async Task<(ScimFailingAdmission Coordinator, ScimTestLog Log)> RestartWithFailingAdmissionAsync(
        CancellationToken cancellationToken
    )
    {
        var coordinator = new ScimFailingAdmission();
        var log = new ScimTestLog();
        _authority.CanRun = true;
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimAdmissionCoordinator>(coordinator);
                    builder.Logging.AddProvider(log);
                },
            },
            cancellationToken);

        return (coordinator, log);
    }
}
