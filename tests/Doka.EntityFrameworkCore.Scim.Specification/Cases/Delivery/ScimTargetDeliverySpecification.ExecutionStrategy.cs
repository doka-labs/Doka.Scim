namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_TransientFailureBeforeTheCommit_StartsAgainAndConfirms(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var failure = new ScimFirstCommandFailure(IsProofInsert, () => new ScimTransientFailure()) { Armed = false };
        await using var pin = await FirstEffectPin.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            builder => builder
                .ReplaceService<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>()
                .AddInterceptors(failure),
            TestCancellationToken);

        pin.Pin = pin.First.MessageId;
        failure.Armed = true;

        // Act
        var result = await pin.DeliverAsync(pin.First, TestCancellationToken);

        // Assert
        // WHY: The first attempt was rolled back at its proof, so the second attempt checks and applies again.
        Assert.Equal(ScimTargetOutcome.Confirmed, result.Outcome);
        Assert.Equal(2, failure.Matches);
        Assert.Equal(2, pin.Checks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_TransientFailureAfterTheCommit_ConfirmsFromTheProofWithoutApplyingAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var failure = new ScimTransientCommitFailure(context => context is TargetDb)
        {
            AfterCommit = true,
            Armed = false,
        };

        await using var pin = await FirstEffectPin.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            builder => builder
                .ReplaceService<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>()
                .AddInterceptors(failure),
            TestCancellationToken);

        pin.Pin = pin.First.MessageId;
        failure.Armed = true;

        // Act
        var result = await pin.DeliverAsync(pin.First, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Confirmed, result.Outcome);
        Assert.Equal(1, failure.Commits);
        Assert.Equal(1, pin.Checks);
    }

    // WHY: SaveChanges batches the fence update and the proof insert into one command.
    private static bool IsProofInsert(
        string command
    ) => command.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimTargetProofs", StringComparison.Ordinal);
}
