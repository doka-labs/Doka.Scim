namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    // WHY: The limit shows only after every allowed attempt, so the case repeats the dispatch past each backoff.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TransientFailuresUnderTheDefaultOptions_EndsAfterFiveAttempts(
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

        var receiver = new Receiver { Outcome = new ScimTargetResult(ScimTargetOutcome.Transient) };
        var worker = sandbox.Dispatch(db, profile, receiver);

        // Act
        for (var pass = 0; pass < 10; pass++)
        {
            await worker.DispatchAsync(TestCancellationToken);
            sandbox.Clock.Advance(TimeSpan.FromSeconds(11));
        }

        // Assert
        Assert.Equal(5, receiver.Calls.Count);
        var message = await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(ScimDeliveryState.Blocked, message.State);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OneTickBeforeNinetyDaysUnderTheDefaultOptions_KeepsTheHistory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);

        // Act
        var messages = await CountHistoryAfterAsync(database, TimeSpan.FromDays(90) - TimeSpan.FromTicks(1));

        // Assert
        Assert.Equal(1, messages);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_NinetyDaysAfterTheDeliveryUnderTheDefaultOptions_DeletesTheHistory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);

        // Act
        var messages = await CountHistoryAfterAsync(database, TimeSpan.FromDays(90));

        // Assert
        Assert.Equal(0, messages);
    }

    /// <summary>Delivers one user, waits, dispatches again and counts the stored messages.</summary>
    private static async Task<int> CountHistoryAfterAsync(
        ScimTestDatabase database,
        TimeSpan age
    )
    {
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var profile = CreateProfile();
        await sandbox
            .Store(db, profile)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        var worker = sandbox.Dispatch(db, profile, new Receiver());

        // WHY: The pass after the delivery drops the payload; only a message without payload reaches its history limit.
        await worker.DispatchAsync(TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);
        sandbox.Clock.Advance(age);
        await worker.DispatchAsync(TestCancellationToken);

        return await db
            .Set<ScimDeliveryMessage>()
            .CountAsync(TestCancellationToken);
    }
}
