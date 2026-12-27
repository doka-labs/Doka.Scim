using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: The clocks of two hosts lie on both sides of the retry deadline. The one behind it still counts on the order of
// the Bulk request while the other one already gave up the earlier part, which only that host cannot restore.
public abstract partial class ScimAsyncRetrySpecification<TServer>
{
    private static ScimAsyncOptions ShortLifetime => new() { RetryLifetime = TimeSpan.FromSeconds(7) };

    [Theory]
    [DatabaseLines(null, 200, "later")]
    [DatabaseLines(1, 424, "stored")]
    public async Task RunPassAsync_PausedPartWasGivenUpByAHostWithAFasterClock_CompletesWith409AndWritesNothing(
        int databaseLevel,
        int efLevel,
        int? failOnErrors,
        int laterStatus,
        string expectedName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, ShortLifetime);
        var (earlier, later) = await AcceptTwoChangesAsync(lab, cancellationToken, failOnErrors);
        var claimed = lab.Statements.HoldTheNextClaim();
        var paused = lab
            .Worker(new ScimAsyncRetryLab.RetryClock())
            .RunPassAsync(cancellationToken);

        await claimed.ReachedByAsync(paused);
        await GiveUpTheEarlierPartAsync(lab, cancellationToken);
        var decided = await lab.StatusAsync(later, cancellationToken);

        // Act
        claimed.Open();
        await paused;

        // Assert
        Assert.Equal(laterStatus, decided);
        Assert.Equal(409, await lab.StatusAsync(earlier, cancellationToken));
        Assert.Equal([expectedName], await lab.UserNamesAsync(cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(earlier, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(later, cancellationToken));
    }

    // WHY: An engine that detects the conflict of the two writes itself also ends the paused part with HTTP 503. That
    // failure invites a repetition which could only end with HTTP 409.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_LastAttemptOfAGivenUpPartMeetsAnOutage_CompletesWith409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, ShortLifetime);
        var (earlier, _) = await AcceptTwoChangesAsync(lab, cancellationToken);
        var clock = new ScimAsyncRetryLab.RetryClock();
        var claimed = lab.Statements.HoldTheNextClaim();
        var paused = lab
            .Worker(clock)
            .RunPassAsync(cancellationToken);

        await claimed.ReachedByAsync(paused);
        await GiveUpTheEarlierPartAsync(lab, cancellationToken);
        lab.Writes.FailFor("earlier");
        clock.Now += lab.Options.RetryLifetime;

        // Act
        claimed.Open();
        await paused;

        // Assert
        Assert.Equal(409, await lab.StatusAsync(earlier, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(earlier, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_GivenUpPartWritesBeforeThePausedLaterOne_KeepsTheOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, ShortLifetime);
        var (earlier, later) = await AcceptTwoChangesAsync(lab, cancellationToken);
        lab.Clock.Now += lab.Options.RetryLifetime;
        lab.Authority.WithheldMethod = "PUT";
        var claimed = lab.Statements.HoldTheNextClaim();
        var paused = lab
            .Worker()
            .RunPassAsync(cancellationToken);

        await claimed.ReachedByAsync(paused);
        lab.Authority.WithheldMethod = null;
        lab.Clock.Now = (await lab.ReadAsync(earlier, cancellationToken)).NextAttempt;
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        var first = await lab.StatusAsync(earlier, cancellationToken);

        // Act
        claimed.Open();
        await paused;

        // Assert
        Assert.Equal(200, first);
        Assert.Equal(200, await lab.StatusAsync(later, cancellationToken));
        Assert.Equal(["later"], await lab.UserNamesAsync(cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(earlier, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(later, cancellationToken));
    }

    /// <summary>Accepts two changes of the same stored user in one Bulk request.</summary>
    private static async Task<(string Earlier, string Later)> AcceptTwoChangesAsync(
        ScimAsyncRetryLab lab,
        CancellationToken cancellationToken,
        int? failOnErrors = null
    )
    {
        var creation = await lab.AcceptUserAsync("stored", cancellationToken);
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        var user = (await lab.ReadAsync(creation, cancellationToken)).Intent.SubjectId;
        var directory = await lab.AcceptBulkAsync(
            [ScimAsyncRetryLab.BulkReplacement(user, "earlier"), ScimAsyncRetryLab.BulkRename(user, "later")],
            cancellationToken,
            failOnErrors);

        return (ScimSecurityEvents.BulkTransaction(directory, 0), ScimSecurityEvents.BulkTransaction(directory, 1));
    }

    /// <summary>
    ///     Runs a host whose clock has reached the retry deadline and which gets no grant for the earlier change.
    /// </summary>
    private static async Task GiveUpTheEarlierPartAsync(
        ScimAsyncRetryLab lab,
        CancellationToken cancellationToken
    )
    {
        lab.Authority.WithheldMethod = "PUT";
        await lab
            .Worker(new ScimAsyncRetryLab.RetryClock { Now = lab.Clock.Now + lab.Options.RetryLifetime })
            .RunPassAsync(cancellationToken);

        lab.Authority.WithheldMethod = null;
    }
}
