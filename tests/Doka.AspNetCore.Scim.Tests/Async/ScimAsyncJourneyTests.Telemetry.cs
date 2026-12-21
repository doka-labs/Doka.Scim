namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    // WHY: The worker runs without the trace of the request that was accepted, so the execution continues the trace
    // stored with the operation. The activity starts before the result is stored.
    [Fact]
    public async Task PostUser_AcceptedInATrace_ExecutesInThatTrace()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        using var telemetry = new ScimTelemetryCapture();
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AcceptedUser) { Async = true },
            cancellationToken);

        telemetry.Leave();

        // Act
        await ResultAsync(
            "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Contains("scim.async.execute", telemetry.Started);
    }
}
