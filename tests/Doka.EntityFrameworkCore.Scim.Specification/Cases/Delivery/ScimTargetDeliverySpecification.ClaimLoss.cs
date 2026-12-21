namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    // WHY: A worker whose lease expired while its receiver was busy must not record its outcome over the claim of
    // the worker that took the message over.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_LeaseExpiredWhileTheReceiverWasBusy_ReportsTheClaimAsLost(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        var profile = CreateProfile();
        await using var db = sandbox.Open();
        await sandbox
            .Store(db, profile)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        await using var first = sandbox.OpenSeparate();
        await using var second = sandbox.OpenSeparate();
        var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new Receiver { Hold = busy };
        var leading = sandbox
            .Dispatch(first, profile, slow)
            .DispatchAsync(TestCancellationToken);

        await slow.Started.Task.WaitAsync(TestCancellationToken);
        sandbox.Clock.Advance(new ScimDeliveryOptions().Lease + TimeSpan.FromSeconds(1));
        var taken = await sandbox
            .Dispatch(second, profile, new Receiver())
            .DispatchAsync(TestCancellationToken);

        // Act
        busy.SetResult();
        var lost = await leading;

        // Assert
        Assert.Equal((ScimDeliveryProgress.Confirmed, ScimDeliveryProgress.ClaimLost), (taken, lost));
    }
}
