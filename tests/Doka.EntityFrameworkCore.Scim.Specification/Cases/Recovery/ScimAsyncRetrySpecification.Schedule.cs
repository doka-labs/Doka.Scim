using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncRetrySpecification<TServer>
{
    [Theory]
    [DatabaseLines(
        0d,
        new[]
        {
            2.5,
            5,
            10,
            20,
            40,
            80,
            150,
            150,
        })]
    [DatabaseLines(
        1d,
        new double[]
        {
            5,
            10,
            20,
            40,
            80,
            160,
            300,
            300,
        })]
    public async Task RunPassAsync_PermanentOutage_WaitsLongerUpToTheMaximumWindow(
        int databaseLevel,
        int efLevel,
        double jitter,
        double[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Jitter = jitter;
        lab.Writes.FailFor("failing");
        var transaction = await lab.AcceptUserAsync("failing", cancellationToken);

        // Act
        var waits = await WaitsAsync(lab, transaction, expected.Length, cancellationToken);

        // Assert
        Assert.Equal(expected, waits);
        Assert.Equal(expected.Length, lab.Writes.Count("failing"));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_CallerCannotBeRestored_WaitsLongerEachTimeAndExecutesOnceItCan(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Jitter = 1;
        lab.Authority.CanRestore = _ => Task.FromResult(false);
        var transaction = await lab.AcceptUserAsync("waiting", cancellationToken);

        // Act
        var waits = await WaitsAsync(lab, transaction, 3, cancellationToken);
        lab.Authority.CanRestore = _ => Task.FromResult(true);
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal([5, 10, 20], waits);
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
    }

    // WHY: The first attempt after the retry lifetime is the last one, so it runs at its end and not a whole window
    // later.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_OutageBeyondTheRetryLifetime_EndsWithTheFailureOfTheAttemptAtItsEnd(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimAsyncOptions { RetryLifetime = TimeSpan.FromSeconds(7) };
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, options);
        lab.Jitter = 1;
        lab.Writes.FailFor("failing");
        var transaction = await lab.AcceptUserAsync("failing", cancellationToken);
        var waits = await WaitsAsync(lab, transaction, 2, cancellationToken);
        if (await lab.StatusAsync(transaction, cancellationToken) is not null)
        {
            throw new InvalidOperationException("The operation ended before its retry lifetime.");
        }

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal([5, 2], waits);
        Assert.Equal(503, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
    }

    // WHY: A write must not be given up at the deadline without having been tried: only a failure ends it there.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_FirstSuccessAfterTheRetryLifetime_CompletesWith201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Writes.FailFor("late");
        var transaction = await lab.AcceptUserAsync("late", cancellationToken);
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        lab.Writes.FailFor();
        lab.Clock.Now += lab.Options.RetryLifetime + TimeSpan.FromHours(1);

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
    }

    // WHY: The migration gives existing rows attempt 0 and due time 0, also those an old worker left claimed.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_ClaimLeftByAnOlderVersion_ExecutesTheOperationAtOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        var transaction = await lab.AcceptUserAsync("before", cancellationToken);
        await lab.ClaimAsAnOlderVersionAsync(transaction, cancellationToken);

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
        Assert.Equal(["before"], lab.Writes.Attempts);
    }

    // WHY: A deadline in the past must not pull the next look forward to now again and again.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_NoGrantBeyondTheRetryLifetime_KeepsWaitingAWholeWindow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimAsyncOptions { RetryLifetime = TimeSpan.FromSeconds(7) };
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, options);
        lab.Jitter = 1;
        lab.Authority.CanRestore = _ => Task.FromResult(false);
        var transaction = await lab.AcceptUserAsync("waiting", cancellationToken);

        // Act
        var waits = await WaitsAsync(lab, transaction, 5, cancellationToken);

        // Assert
        Assert.Equal([5, 2, 20, 40, 80], waits);
        Assert.Null(await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(0, await lab.EventsAsync(transaction, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_SensitiveInputExpiresWithoutAGrant_LooksAtItsExpiryAndCompletesWith409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimAsyncOptions { SensitiveInputLifetime = TimeSpan.FromSeconds(7) };
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, options);
        lab.Jitter = 1;
        lab.Authority.CanRestore = _ => Task.FromResult(false);
        var transaction = await lab.AcceptUserAsync("waiting", cancellationToken, "t1meMa$heen");
        var waits = await WaitsAsync(lab, transaction, 2, cancellationToken);
        lab.Authority.CanRestore = _ => Task.FromResult(true);

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal([5, 2], waits);
        Assert.Equal(409, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
        Assert.Empty(lab.Writes.Attempts);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_NextAttemptCannotBeStored_ReturnsAtTheTimeOfTheClaimAndExecutesOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Jitter = 1;
        lab.Writes.FailFor("failing");
        lab.Statements.FailTheNextUpdates("Started.? = NULL");
        var transaction = await lab.AcceptUserAsync("failing", cancellationToken);
        await RunPassesAsync(lab.Worker(), 3, cancellationToken);
        var waiting = await lab.ReadAsync(transaction, cancellationToken);
        lab.Writes.FailFor();
        lab.Clock.Now = waiting.NextAttempt;

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal(
            ScimAsyncRetryLab.RetryClock.Start + ScimAsyncRetryLab.WriteBudget + lab.Options.RetryDelay,
            waiting.NextAttempt);

        Assert.NotNull(waiting.Started);
        Assert.Equal(["failing", "failing"], lab.Writes.Attempts);
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_FinalFailureCannotBeStored_StoresItWithTheNextAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimAsyncOptions { RetryLifetime = TimeSpan.FromSeconds(7) };
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, options);
        lab.Jitter = 1;
        lab.Writes.FailFor("failing");
        var transaction = await lab.AcceptUserAsync("failing", cancellationToken);
        lab.Clock.Now += options.RetryLifetime;

        // WHY: The attempt answers the first refused result with a second try of its own.
        lab.Statements.FailTheNextUpdates("Completed", 2);
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        var refused = await lab.StatusAsync(transaction, cancellationToken);
        var waiting = await lab.ReadAsync(transaction, cancellationToken);

        // Act
        lab.Clock.Now = waiting.NextAttempt;
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Null(refused);
        Assert.Null(waiting.Started);
        Assert.Equal(503, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_MutuallyDependentPartsRecover_AttemptsAndCompletesThemTogether(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Jitter = 1;
        lab.Writes.FailFor("ada", "bob");
        var directory = await lab.AcceptBulkAsync(
            [ScimAsyncRetryLab.BulkUser("ada", "bob"), ScimAsyncRetryLab.BulkUser("bob", "ada")],
            cancellationToken);

        var parts = new[]
        {
            ScimSecurityEvents.BulkTransaction(directory, 0), ScimSecurityEvents.BulkTransaction(directory, 1),
        };

        await RunPassesAsync(lab.Worker(), 3, cancellationToken);
        var first = await lab.ReadAsync(parts[0], cancellationToken);
        var second = await lab.ReadAsync(parts[1], cancellationToken);

        // Act
        lab.Writes.FailFor();
        lab.Clock.Now = first.NextAttempt;
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal((1, ScimAsyncRetryLab.RetryClock.Start.AddSeconds(5)), (first.Attempts, first.NextAttempt));
        Assert.Equal((first.Attempts, first.NextAttempt), (second.Attempts, second.NextAttempt));
        foreach (var part in parts)
        {
            Assert.Equal(201, await lab.StatusAsync(part, cancellationToken));
            Assert.Equal(1, await lab.EventsAsync(part, cancellationToken));
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_FirstBulkPartRecovers_ExecutesEveryPartInOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Writes.FailFor("manager");
        await lab.AcceptBulkAsync(
            [
                ScimAsyncRetryLab.BulkUser("manager"),
                ScimAsyncRetryLab.BulkUser("report", "manager"),
                ScimAsyncRetryLab.BulkUser("other"),
            ],
            cancellationToken);

        await RunPassesAsync(lab.Worker(), 3, cancellationToken);
        lab.Writes.FailFor();
        lab.Clock.Now += lab.Options.RetryDelay;

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal(["manager", "manager", "report", "other"], lab.Writes.Attempts);
    }

    /// <summary>
    ///     Runs one pass at each due time of the operation and returns the seconds until the next one. The clock ends
    ///     at the last due time.
    /// </summary>
    private static async Task<double[]> WaitsAsync(
        ScimAsyncRetryLab lab,
        string transaction,
        int attempts,
        CancellationToken cancellationToken
    )
    {
        var worker = lab.Worker();
        var waits = new double[attempts];
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            await worker.RunPassAsync(cancellationToken);
            var record = await lab.ReadAsync(transaction, cancellationToken);
            waits[attempt] = (record.NextAttempt - lab.Clock.Now).TotalSeconds;
            lab.Clock.Now = record.NextAttempt;
        }

        return waits;
    }
}
