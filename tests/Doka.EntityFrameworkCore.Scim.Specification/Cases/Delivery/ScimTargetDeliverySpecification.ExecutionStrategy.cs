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
            builder => ScimRetryingExecutionStrategy
                .Use(builder)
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
            builder => ScimRetryingExecutionStrategy
                .Use(builder)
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

    [Theory]
    [DatabaseLines]
    public async Task RepairAsync_TransientFailureBeforeTheCommit_StartsAgainAndReturnsTheProof(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var failure = new ScimFirstCommandFailure(IsProofInsert, () => new ScimTransientFailure()) { Armed = false };
        await using var pin = await StartRetryingAsync(databaseLevel, efLevel, failure);
        failure.Armed = true;

        // Act
        var proof = await pin.RepairAsync(TestCancellationToken);

        // Assert
        // WHY: How many commands insert the proofs depends on how the engine batches them; the failed one is the first.
        Assert.NotNull(proof);
        Assert.True(failure.Matches > 1);
    }

    [Theory]
    [DatabaseLines]
    public async Task RepairAsync_TransientFailureAfterTheCommit_ReturnsTheStoredProof(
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

        await using var pin = await StartRetryingAsync(databaseLevel, efLevel, failure);
        failure.Armed = true;

        // Act
        var proof = await pin.RepairAsync(TestCancellationToken);

        // Assert
        Assert.NotNull(proof);
        Assert.Equal(1, failure.Commits);
        await using var target = pin.Targets.CreateDbContext();

        // WHY: One proof belongs to the redelivered message and one to the repair; a second application adds more.
        Assert.Equal(
            2,
            await target
                .Set<ScimTargetProofRow>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfirmEffectAsync_TransientFailure_ReadsTheProofAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var failure = new ScimFirstCommandFailure(_ => true, () => new ScimTransientFailure()) { Armed = false };
        await using var pin = await StartRetryingAsync(databaseLevel, efLevel, failure);
        var projected = pin.First with { AccountProjection = true };
        var delivered = await pin.DeliverAsync(projected, TestCancellationToken);
        failure.Armed = true;

        // Act
        var evidence = await pin.Sink.ConfirmEffectAsync(
            projected,
            pin.Projection.Incarnation.ToString(),
            TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Confirmed, delivered.Outcome);
        Assert.NotNull(evidence);
        Assert.True(failure.Matches > 1);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetManagementProofAsync_TransientFailure_ReadsTheProofAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var failure = new ScimFirstCommandFailure(_ => true, () => new ScimTransientFailure()) { Armed = false };
        await using var pin = await StartRetryingAsync(databaseLevel, efLevel, failure);
        var managed = pin.First with
        {
            Management = new ScimTargetResumeMarker(Guid.NewGuid(), "status", pin.Projection.Incarnation, 1, 1),
        };

        var delivered = await pin.DeliverAsync(managed, TestCancellationToken);
        failure.Armed = true;

        // Act
        var evidence = await pin.Sink.GetManagementProofAsync(managed, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Confirmed, delivered.Outcome);
        Assert.NotNull(evidence);
        Assert.True(failure.Matches > 1);
    }

    private async Task<FirstEffectPin> StartRetryingAsync(
        int databaseLevel,
        int efLevel,
        IInterceptor failure
    )
    {
        var pin = await FirstEffectPin.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            builder => ScimRetryingExecutionStrategy
                .Use(builder)
                .AddInterceptors(failure),
            TestCancellationToken);

        pin.Pin = pin.First.MessageId;

        return pin;
    }

    // WHY: SaveChanges batches the fence update and the proof insert into one command.
    private static bool IsProofInsert(
        string command
    ) => command.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimTargetProofs", StringComparison.Ordinal);
}
