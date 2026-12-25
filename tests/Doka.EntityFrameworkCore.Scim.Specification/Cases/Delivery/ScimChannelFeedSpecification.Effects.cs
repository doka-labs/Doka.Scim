using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A lifecycle event that reports an effect which an application confirmed in its own database: it needs that
///     proof, keeps the order of the effects and exists once for each signal.
/// </summary>
public abstract partial class ScimChannelFeedSpecification<TServer>
{
    // WHY: The application answers nothing for an effect that is not committed there, and after a rollback.
    [Theory]
    [DatabaseLines]
    public async Task PublishConfirmedLifecycleAsync_EffectWithoutAProof_Returns404WithoutAnEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lab.SignalAsync("first"));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.NotFound,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Empty(await lab.EventsAsync(FeedLab.AllFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PublishConfirmedLifecycleAsync_LaterEffectBeforeItsPredecessor_Returns409WithoutAnEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.Confirm(Effect("first", 1, true));
        lab.Confirm(Effect("second", 2, false));

        // Act
        var failure = await Record.ExceptionAsync(() => lab.SignalAsync("second"));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Empty(await lab.EventsAsync(FeedLab.AllFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PublishConfirmedLifecycleAsync_SignalRepeatedAfterItsSuccessor_ReturnsItsFirstEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.Confirm(Effect("first", 1, true));
        lab.Confirm(Effect("second", 2, false));
        var first = await lab.SignalAsync("first");
        await lab.SignalAsync("second");
        await lab.RestartAsync();

        // Act
        var repeated = await lab.SignalAsync("first");

        // Assert
        Assert.Equal(first, repeated);
        Assert.Equal(
            ["first", "second"],
            (await lab.EventsAsync(FeedLab.AllFeed))
            .Select(claims => Text(claims, "txn"))
            .ToArray());
    }

    // WHY: The application repeats a signal until it gets the event identifier. A commit without an answer, before or
    // after it reached the database, must not produce a second event for the same effect.
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PublishConfirmedLifecycleAsync_CommitWithoutConfirmation_KeepsOneEventForTheRepeatedSignal(
        int databaseLevel,
        int efLevel,
        bool committed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimTransientCommitFailure(_ => true)
        {
            Armed = false,
            AfterCommit = committed,
        };

        await using var lab = await FeedLab.StartAsync(database, cancellationToken, failure);
        lab.Confirm(Effect("first", 1, true));
        failure.Armed = true;
        Assert.NotNull(await Record.ExceptionAsync(() => lab.SignalAsync("first")));
        failure.Armed = false;

        // Act
        await lab.SignalAsync("first");

        // Assert
        Assert.True(failure.Commits > 0);
        var claims = Assert.Single(await lab.EventsAsync(FeedLab.AllFeed));
        Assert.Equal("first", Text(claims, "txn"));
    }

    private static ScimApplicationEffect Effect(
        string signal,
        long sequence,
        bool active
    ) => new(
        "channels",
        "source",
        "application",
        "link",
        signal,
        "/Users/1",
        signal,
        "effect-" + signal,
        sequence,
        sequence,
        1,
        1,
        active,
        new DateTimeOffset(
            2026,
            1,
            1,
            0,
            0,
            0,
            TimeSpan.Zero));
}
