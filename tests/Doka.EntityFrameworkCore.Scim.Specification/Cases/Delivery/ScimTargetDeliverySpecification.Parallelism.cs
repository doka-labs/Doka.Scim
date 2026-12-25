namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    // WHY: Two mappings of one target are two pipelines that share the parallelism of the target inventory; the
    // second dispatcher decides while the first holds its claim uncommitted, and the first receiver stays busy until
    // the second has decided, so the claim is still open when the second counts.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecondMappingOfTheTargetRacingAClaim_StaysWithinTheParallelism(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        var profile = CreateProfile();
        var audit = CreateProfile("audit");
        await using var db = sandbox.Open();
        foreach (var arranged in new[] { profile, audit })
        {
            await Dispatcher(sandbox, db, arranged, new Receiver())
                .DispatchAsync(TestCancellationToken);
        }

        await Store(sandbox, db)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        var gate = new ScimDecisionGate();
        var hold = new ScimCommandHold(
            command => ScimDecisionGate.IsStatement(command, "UPDATE", "ScimDeliveryMessages"),
            gate,
            ScimDecisionGate.HasLockingReads(database));

        await using var first = sandbox.OpenSeparate(gate, hold);
        await using var second = sandbox.OpenSeparate(gate, hold);
        var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hold.Start();
        var leading = Dispatcher(sandbox, first, profile, new Receiver { Hold = busy })
            .DispatchAsync(TestCancellationToken);

        await hold.Holding.WaitAsync(TestCancellationToken);

        // Act
        var racing = Dispatcher(sandbox, second, audit, new Receiver())
            .DispatchAsync(TestCancellationToken);

        await ScimLockWait.BlockedOrDoneAsync(db, racing, TestCancellationToken);
        gate.Reach();
        var raced = await racing;
        busy.SetResult();
        var led = await leading;

        // Assert
        Assert.Equal((ScimDeliveryProgress.Confirmed, ScimDeliveryProgress.Idle), (led, raced));
    }

    private static EfScimStore<TestDb> Store(
        Sandbox sandbox,
        TestDb db
    ) => new(
        db,
        new ScimUserNamePreparation(),
        sandbox.Clock,
        [],
        [new ScimDeliveryMapping<TestDb>(CreateProfile()), new ScimDeliveryMapping<TestDb>(CreateProfile("audit"))]);

    private static EfScimDeliveryDispatcher<TestDb> Dispatcher(
        Sandbox sandbox,
        TestDb db,
        ScimDeliveryProfile profile,
        Receiver receiver,
        ScimDeliveryOptions? options = null
    ) => new(Store(sandbox, db), profile, receiver, sandbox.Clock, options ?? new ScimDeliveryOptions());
}
