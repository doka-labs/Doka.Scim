namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFdoTransferSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_NewerGenerationActive_TheOutdatedWorkerKeepsTheProof(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        await using var outdated = await StartAsync(
            database,
            new ScimFdoLabSettings
            {
                Clock = clock,
                Retention = TimeSpan.FromDays(1),
            },
            cancellationToken);

        await using var current = await StartAsync(database, NewerGeneration(clock), cancellationToken);
        await outdated.ArrangeDeliveredAsync();
        await current.ActivateAsync(outdated.Settings.Generation);
        clock.Advance(TimeSpan.FromDays(2));

        // Act
        await outdated.DispatchAsync();

        // Assert
        Assert.NotNull((await current.ReadTransferAsync()).EvidenceId);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_NewerGenerationActive_TheOutdatedWorkerLeavesTheExpiredCopyUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        await using var outdated = await StartAsync(
            database,
            new ScimFdoLabSettings
            {
                Clock = clock,
                Retention = TimeSpan.FromDays(1),
            },
            cancellationToken);

        await using var current = await StartAsync(database, NewerGeneration(clock), cancellationToken);
        await outdated.ArrangeInterruptedAsync();
        await outdated.DispatchAsync();
        await outdated.CreateAsync(ScimFdoDeliveryLab.Scope);
        await current.ActivateAsync(outdated.Settings.Generation);
        outdated.ArrangeExpired();

        // Act
        await outdated.DispatchAsync();

        // Assert
        var transfer = await current.ReadTransferAsync();
        Assert.NotNull(transfer.Envelope);
        Assert.Equal((null, 1L), (transfer.ErasureReason, transfer.Revision));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_NewerGenerationActive_ItsWorkerRemovesTheProofAfterItsOwnRetention(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        await using var outdated = await StartAsync(
            database,
            new ScimFdoLabSettings
            {
                Clock = clock,
                Retention = TimeSpan.FromDays(1),
            },
            cancellationToken);

        await using var current = await StartAsync(database, NewerGeneration(clock), cancellationToken);
        await outdated.ArrangeDeliveredAsync();
        await current.ActivateAsync(outdated.Settings.Generation);
        clock.Advance(TimeSpan.FromDays(90) - TimeSpan.FromTicks(1));
        await current.DispatchAsync();
        var before = (await current.CountRowsAsync())[1];
        clock.Advance(TimeSpan.FromTicks(1));

        // Act
        await current.DispatchAsync();

        // Assert
        Assert.Equal(1, before);
        Assert.Equal(0, (await current.CountRowsAsync())[1]);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_FullBacklogOfEachKind_OnePassSharesOneHundredTransfers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        await using var lab = await StartAsync(database, new ScimFdoLabSettings { Clock = clock }, cancellationToken);
        await ArrangeMixedBacklogAsync(lab);

        // Act
        await lab.DispatchAsync();

        // Assert
        var remaining = await lab.ReadTransfersAsync();
        var erased = remaining.Count(row => row.ErasureReason == "transfer-expired");
        var ended = remaining.Count(row => row.ErasureReason == "retired");
        var removed = 300 - remaining.Count;
        Assert.Equal((34, 33, 33), (erased, ended, removed));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_FullBacklogOfEachKind_TheNextPassesHandleTheRest(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        await using var lab = await StartAsync(database, new ScimFdoLabSettings { Clock = clock }, cancellationToken);
        await ArrangeMixedBacklogAsync(lab);
        await lab.DispatchAsync();
        await lab.DispatchAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        var remaining = await lab.ReadTransfersAsync();
        Assert.Equal(200, remaining.Count);
        Assert.All(remaining, row => Assert.Equal((true, 2L), (row.Envelope is null, row.Revision)));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OneSettledTransferBesideAFullBatchOfExpiredCopies_HandlesBothKindsWithinTheBatch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        await using var lab = await StartAsync(database, new ScimFdoLabSettings { Clock = clock }, cancellationToken);
        await lab.ArrangeInterruptedAsync();
        await lab.AddTransfersAsync(100, clock.GetUtcNow(), true);
        await lab.AddTransfersAsync(1, clock.GetUtcNow() + TimeSpan.FromHours(1));

        // Act
        await lab.DispatchAsync();

        // Assert
        var handled = (await lab.ReadTransfersAsync())
            .Where(row => row.Revision != 1)
            .ToArray();

        Assert.Equal(100, handled.Length);
        Assert.Single(handled, row => row.ErasureReason == "retired");
    }

    /// <summary>Adds a full batch of expired copies, of settled transfers and of confirmed ones past their
    /// retention.</summary>
    private static async Task ArrangeMixedBacklogAsync(
        ScimFdoDeliveryLab lab
    )
    {
        var now = lab.Settings.Clock.GetUtcNow();
        await lab.ArrangeInterruptedAsync();
        await lab.AddTransfersAsync(100, now, true);
        await lab.AddTransfersAsync(100, now + TimeSpan.FromHours(1));
        await lab.AddConfirmedTransfersAsync(100, now - TimeSpan.FromDays(90));
    }

    private static ScimFdoLabSettings NewerGeneration(
        ScimFdoLabClock clock
    ) => new()
    {
        Clock = clock,
        Generation = 3,
    };
}
