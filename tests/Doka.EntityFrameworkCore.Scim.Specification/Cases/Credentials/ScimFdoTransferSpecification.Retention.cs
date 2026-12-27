using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFdoTransferSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AtTheDeadline_BlocksAndErasesTheEnvelope(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var setup = new ScimFdoLabSettings { Clock = clock };
        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();
        clock.Advance(TimeSpan.FromHours(24));

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Empty(lab.DeliveryOwner.Imports);
        Assert.Null((await lab.ReadTransferAsync()).Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_LastTickBeforeTheDeadline_KeepsTheEnvelope(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var setup = new ScimFdoLabSettings
        {
            Clock = clock,
            Importing = (_, _) => Task.FromResult<ScimFdoOwnerResult?>(
                new ScimFdoOwnerResult(ScimTargetOutcome.Transient)),
        };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();
        clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromTicks(1));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.NotNull((await lab.ReadTransferAsync()).Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeadlinePassesDuringTheAuthorization_BlocksWithoutAnImport(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var setup = new ScimFdoLabSettings
        {
            Clock = clock,

            // WHY: The dispatcher authorizes the message first; the receiver authorizes the voucher right before use.
            Authorizing = number =>
            {
                if (number == 2)
                {
                    clock.Advance(TimeSpan.FromHours(24));
                }
            },
        };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Empty(lab.DeliveryOwner.Imports);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ImportOutlivesTheDeadline_CancelsTheImport(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var cancelled = false;
        var setup = new ScimFdoLabSettings
        {
            Clock = clock,
            Importing = async (_, token) =>
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                finally
                {
                    cancelled = token.IsCancellationRequested;
                }

                return null;
            },
        };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();
        clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromMilliseconds(20));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.True(cancelled);
        Assert.False(cancellationToken.IsCancellationRequested);
        Assert.Null((await lab.ReadTransferAsync()).ConfirmedTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MoreExpiredTransfersThanOnePassCleans_ARestartedHostErasesTheRest(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var setup = new ScimFdoLabSettings { Clock = clock };
        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeInterruptedAsync();
        await lab.AddTransfersAsync(101, clock.GetUtcNow());
        await lab.DispatchAsync();
        var afterOnePass = await lab.CountEnvelopesAsync();
        await using var restarted = await StartAsync(database, setup, cancellationToken);

        // Act
        await restarted.DispatchAsync();

        // Assert
        Assert.Equal(1, afterOnePass);
        Assert.Equal(0, await restarted.CountEnvelopesAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MoreEndedTransfersThanOnePassRemoves_TheNextPassRemovesTheRest(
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
        await lab.AddTransfersAsync(101, clock.GetUtcNow());
        await lab.DispatchAsync();
        await lab.DispatchAsync();
        clock.Advance(TimeSpan.FromDays(90));
        await lab.DispatchAsync();
        var afterOnePass = (await lab.CountRowsAsync())[1];

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Equal(1, afterOnePass);
        Assert.Equal(0, (await lab.CountRowsAsync())[1]);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CleanupErasesTheEnvelopeDuringTheImport_StillConfirmsTheTransfer(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        await using var other = await StartAsync(database, new ScimFdoLabSettings { Clock = clock }, cancellationToken);

        var duringImport = new List<byte[]?>();
        var setup = new ScimFdoLabSettings
        {
            Clock = clock,
            Importing = ReachTheDeadlineDuringTheImport(clock, other, duringImport),
        };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Null(Assert.Single(duringImport));
        Assert.NotNull((await lab.ReadTransferAsync()).ConfirmedTicks);
        Assert.Single(lab.DeliveryOwner.Imports);
    }

    [Theory]
    [DatabaseLines(0, 90)]
    [DatabaseLines(7, 7)]
    public async Task DispatchAsync_ConfirmedTransferAtTheRetentionCutoff_RemovesItOnlyThen(
        int databaseLevel,
        int efLevel,
        int configuredDays,
        int effectiveDays
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        TimeSpan? configured = configuredDays == 0
            ? null
            : TimeSpan.FromDays(configuredDays);

        var setup = new ScimFdoLabSettings
        {
            Clock = clock,
            Retention = configured,
        };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeDeliveredAsync();
        clock.Advance(TimeSpan.FromDays(effectiveDays) - TimeSpan.FromTicks(1));
        await lab.DispatchAsync();
        var before = (await lab.CountRowsAsync())[1];
        clock.Advance(TimeSpan.FromTicks(1));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Equal(1, before);
        Assert.Equal(0, (await lab.CountRowsAsync())[1]);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ExpiredUnconfirmedTransferAfterTheRetention_KeepsTheRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var setup = new ScimFdoLabSettings { Clock = clock };
        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();
        clock.Advance(TimeSpan.FromHours(24));
        await lab.DispatchAsync();
        clock.Advance(TimeSpan.FromDays(365));

        // Act
        await lab.DispatchAsync();

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Null(transfer.ConfirmedTicks);
        Assert.Null(transfer.Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ConfirmedTransferWithAnOpenMessageAfterTheRetention_KeepsTheRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var setup = new ScimFdoLabSettings { Clock = clock };
        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeDeliveredAsync();
        await lab.ReopenMessageAsync();
        clock.Advance(TimeSpan.FromDays(365));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.NotNull((await lab.ReadTransferAsync()).ConfirmedTicks);
    }

    /// <summary>Lets another worker dispatch after the deadline, and records the envelope it leaves.</summary>
    private static Func<int, CancellationToken, Task<ScimFdoOwnerResult?>> ReachTheDeadlineDuringTheImport(
        ScimFdoLabClock clock,
        ScimFdoDeliveryLab other,
        List<byte[]?> envelopes
    ) => async (_, _) =>
    {
        clock.Advance(TimeSpan.FromHours(24));
        await other.DispatchAsync();
        envelopes.Add((await other.ReadTransferAsync()).Envelope);

        return null;
    };
}
