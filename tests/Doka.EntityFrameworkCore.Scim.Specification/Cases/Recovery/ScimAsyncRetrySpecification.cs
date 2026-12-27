using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The schedule on which workers repeat accepted operations, and how several workers share them.</summary>
public abstract partial class ScimAsyncRetrySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAsyncRetrySpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_WriteFailedAndTheClockStands_DoesNotRepeatIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Writes.FailFor("failing");
        await lab.AcceptUserAsync("failing", cancellationToken);
        var worker = lab.Worker();

        // Act
        await RunPassesAsync(worker, 3, cancellationToken);

        // Assert
        Assert.Equal(1, lab.Writes.Count("failing"));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_CallerCannotBeRestoredAndTheClockStands_LooksOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Authority.CanRestore = _ => Task.FromResult(false);
        var transaction = await lab.AcceptUserAsync("waiting", cancellationToken);
        var worker = lab.Worker();

        // Act
        await RunPassesAsync(worker, 3, cancellationToken);

        // Assert
        Assert.Single(lab.Authority.Restorations);
        Assert.Null(await lab.StatusAsync(transaction, cancellationToken));
    }

    // WHY: A pass handles 32 operations. Operations that wait for their next attempt must not use them up.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_FortyWaitingOperationsBeforeADueOne_CompletesTheDueOneInTheSamePass(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        var failing = Enumerable
            .Range(0, 40)
            .Select(index => FormattableString.Invariant($"failing-{index}"))
            .ToArray();

        lab.Writes.FailFor(failing);
        foreach (var name in failing)
        {
            await lab.AcceptUserAsync(name, cancellationToken);
        }

        var worker = lab.Worker();
        await RunPassesAsync(worker, 3, cancellationToken);
        var due = await lab.AcceptUserAsync("due", cancellationToken);

        // Act
        await RunPassesAsync(worker, 1, cancellationToken);

        // Assert
        Assert.Equal(201, await lab.StatusAsync(due, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_FortyBulkPartsBehindAWaitingOne_CompletesALaterRequestInTheSamePass(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Writes.FailFor("failing");
        await lab.AcceptBulkAsync(
            Enumerable
                .Range(0, 40)
                .Select(index => FormattableString.Invariant($"behind-{index}"))
                .Prepend("failing")
                .Select(name => ScimAsyncRetryLab.BulkUser(name)),
            cancellationToken);

        lab.Clock.Now += TimeSpan.FromTicks(1);
        var due = await lab.AcceptUserAsync("due", cancellationToken);

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal(201, await lab.StatusAsync(due, cancellationToken));
    }

    private async Task<ScimAsyncRetryLab> StartAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken,
        ScimAsyncOptions? options = null
    ) => await ScimAsyncRetryLab.StartAsync(
        await Server.CreateAsync(databaseLevel, efLevel, cancellationToken),
        options ?? new ScimAsyncOptions(),
        cancellationToken);

    private static async Task RunPassesAsync(
        ScimAsyncExecutor worker,
        int passes,
        CancellationToken cancellationToken
    )
    {
        for (var pass = 0; pass < passes; pass++)
        {
            await worker.RunPassAsync(cancellationToken);
        }
    }
}
