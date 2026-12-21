namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    // WHY: The dispatcher runs without the trace of the write that staged the message, so the delivery continues
    // the trace stored with the message.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MessageStagedInAnotherTrace_DeliversItInThatTrace(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        var profile = CreateProfile();
        await using var db = sandbox.Open();
        using var telemetry = new ScimTelemetryCapture();
        await sandbox
            .Store(db, profile)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        telemetry.Leave();

        // Act
        var progress = await sandbox
            .Dispatch(db, profile, new Receiver())
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Single(telemetry.Activities, activity => activity.OperationName == "scim.delivery.deliver");
    }
}
