namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    // WHY: A dispatch that crashes after the external effect, the expiry of its lease and the restarted dispatch are
    // one retry scenario; the contract is that the outcome stays uncertain and only a safe receiver gets the
    // identical message again.
    [Theory]
    [DatabaseLines(true, ScimDeliveryProgress.Confirmed, 2)]
    [DatabaseLines(false, ScimDeliveryProgress.Blocked, 1)]
    public async Task DispatchAsync_RestartAfterCrashFollowingExternalEffect_RepeatsTheIdenticalMessageOnlyWhenSafe(
        int databaseLevel,
        int efLevel,
        bool safeReplay,
        ScimDeliveryProgress expected,
        int calls
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        var profile = await ArrangeCrashingDeliveryAsync(sandbox);
        var receiver = new Receiver { Safe = safeReplay };

        // Act
        var (crash, progress) = await CrashAndRestartAsync(sandbox, profile, receiver);

        // Assert
        Assert.IsType<OperationCanceledException>(crash, exactMatch: false);
        Assert.Equal(expected, progress);
        Assert.Single(receiver.Effects);
        Assert.Single(
            receiver
                .Calls
                .Select(message => message.MessageId)
                .Distinct());

        Assert.Equal(calls, receiver.Calls.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RestartAfterCrashWithAnUnsafeReplay_LeavesTheMessageInAnUnknownState(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        var profile = await ArrangeCrashingDeliveryAsync(sandbox);
        var receiver = new Receiver { Safe = false };

        // Act
        await CrashAndRestartAsync(sandbox, profile, receiver);

        // Assert
        await using var db = sandbox.Open();
        var message = await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(ScimDeliveryState.Unknown, message.State);
    }

    private static async Task<ScimDeliveryProfile> ArrangeCrashingDeliveryAsync(
        Sandbox sandbox
    )
    {
        var profile = CreateProfile();
        await using var db = sandbox.Open();
        await sandbox
            .Store(db, profile)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        return profile;
    }

    // WHY: The first dispatch crashes after the receiver applied the effect, and the restart 31 seconds later
    // dispatches the same message again; the order of crash, clock advance and restart is the scenario.
    private static async Task<(Exception? Crash, ScimDeliveryProgress Progress)> CrashAndRestartAsync(
        Sandbox sandbox,
        ScimDeliveryProfile profile,
        Receiver receiver
    )
    {
        Exception? crash;
        using var process = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        receiver.CrashingProcess = process;
        await using (var work = sandbox.Open())
        {
            crash = await Record.ExceptionAsync(() => sandbox
                .Dispatch(work, profile, receiver)
                .DispatchAsync(process.Token));
        }

        sandbox.Clock.Advance(TimeSpan.FromSeconds(31));
        receiver.CrashingProcess = null;
        await using var restart = sandbox.Open();
        var progress = await sandbox
            .Dispatch(restart, profile, receiver)
            .DispatchAsync(TestCancellationToken);

        return (crash, progress);
    }

    // WHY: A transient result with a retry delay and a later dispatch past both budgets are one retry scenario; the
    // contract is that the later dispatch starts no further attempt.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ReceiverRetryAfterPastEitherBudget_StartsNoFurtherAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var profile = CreateProfile();
        await sandbox
            .Store(db, profile)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        var receiver = new Receiver
        {
            Outcome = new ScimTargetResult(ScimTargetOutcome.Transient, TimeSpan.FromMinutes(3)),
        };

        var worker = sandbox.Dispatch(db, profile, receiver);

        // Act
        var first = await worker.DispatchAsync(TestCancellationToken);
        var attempts = (await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken)).Attempts;

        sandbox.Clock.Advance(TimeSpan.FromHours(1));
        var later = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, first);
        Assert.Equal(1, attempts);
        Assert.Equal(ScimDeliveryProgress.Idle, later);
    }

    // WHY: A second worker dispatching while the first receiver is still pending is one concurrency scenario; the
    // contract is that the second worker stays idle until the first completes and then delivers the next message.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ConcurrentWorkerWhileReceiverIsPending_CannotOvertakeTheReceiver(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var first = sandbox.Open();
        await using var second = sandbox.Open();
        var profile = CreateProfile();
        var store = sandbox.Store(first, profile);
        await store.CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);
        await store.CreateUserAsync(Scope, new ScimUserCreate("bob"), TestCancellationToken);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receiver = new Receiver { Hold = hold };

        // Act
        var active = sandbox
            .Dispatch(first, profile, receiver)
            .DispatchAsync(TestCancellationToken);

        await receiver.Started.Task.WaitAsync(TestCancellationToken);
        ScimDeliveryProgress overtaking;
        try
        {
            overtaking = await sandbox
                .Dispatch(second, profile, receiver)
                .DispatchAsync(TestCancellationToken);
        }
        finally
        {
            hold.SetResult();
        }

        var completed = await active;
        var next = await sandbox
            .Dispatch(second, profile, receiver)
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, overtaking);
        Assert.Equal(ScimDeliveryProgress.Confirmed, completed);
        Assert.Equal(ScimDeliveryProgress.Confirmed, next);
        Assert.Equal(2, receiver.Effects.Count);
    }
}
