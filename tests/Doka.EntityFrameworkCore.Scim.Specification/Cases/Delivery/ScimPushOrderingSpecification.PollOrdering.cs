using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A poll page follows the rules of a push lease: prerequisites, subject order and feed order.</summary>
public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PollAsync_DependentEventBeforeItsPrerequisiteIsAcknowledged_WithholdsTheDependentEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);

        // Act
        var page = await PollFeedAsync(lab.Store, "{}", 10, cancellationToken);

        // Assert
        Assert.Equal(
            [ScimPushOrderingValues.PushLab.First.Id, ScimPushOrderingValues.PushLab.Independent.Id],
            page.Sets.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_AfterThePrerequisiteIsAcknowledged_ReturnsTheDependentEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await PollFeedAsync(lab.Store, "{}", 10, cancellationToken);

        // Act
        var page = await PollFeedAsync(lab.Store, "{\"ack\":[\"create-user\"]}", 10, cancellationToken);

        // Assert
        Assert.Contains(ScimPushOrderingValues.PushLab.Dependent.Id, page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_LaterEventOfAnUnacknowledgedSubject_WithholdsTheLaterEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await StageSubjectChangesAsync(lab.Store, cancellationToken);
        await PollFeedAsync(lab.Store, "{}", 10, cancellationToken);

        // Act
        var page = await PollFeedAsync(lab.Store, "{}", 10, cancellationToken);

        // Assert
        Assert.Contains("first-change", page.Sets.Keys);
        Assert.DoesNotContain("second-change", page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_AfterTheEarlierEventOfTheSubjectIsAcknowledged_ReturnsTheLaterEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await StageSubjectChangesAsync(lab.Store, cancellationToken);
        await PollFeedAsync(lab.Store, "{}", 10, cancellationToken);

        // Act
        var page = await PollFeedAsync(lab.Store, "{\"ack\":[\"first-change\"]}", 10, cancellationToken);

        // Assert
        Assert.Contains("second-change", page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_LaterEventOfASubjectWithABlockedPublication_WithholdsTheLaterEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, _ => { }, _ => { }, cancellationToken);
        await using var scope = host.CreateScope();
        var now = DateTimeOffset.UtcNow.UtcTicks;
        await AddPublicationsAsync(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            ScimPushOrderingValues.PushLab.Feed,
            [("blocked", "1", 1, now - 1000, null), ("after-block", "1", 2, now, [7]), ("other", "9", 1, now, [9])],
            cancellationToken);

        // Act
        var page = await PollFeedAsync(
            scope.ServiceProvider.GetRequiredService<IScimSetStore>(),
            "{}",
            10,
            cancellationToken);

        // Assert
        Assert.Equal(["other"], page.Sets.Keys);
    }

    // WHY: Publication times come from host clocks, which can step back; the later revision carries the earlier time.
    [Theory]
    [DatabaseLines]
    public async Task PollAsync_LaterRevisionPublishedAtAnEarlierTime_ReturnsTheEarlierRevisionFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, _ => { }, _ => { }, cancellationToken);
        await using var scope = host.CreateScope();
        var now = DateTimeOffset.UtcNow.UtcTicks;
        await AddPublicationsAsync(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            ScimPushOrderingValues.PushLab.Feed,
            [
                ("first-revision", "1", 1, now, [1]),
                ("second-revision", "1", 2, now - 1000, [2]),
                ("other", "9", 1, now - 500, [9]),
            ],
            cancellationToken);

        // Act
        var page = await PollFeedAsync(
            scope.ServiceProvider.GetRequiredService<IScimSetStore>(),
            "{}",
            1,
            cancellationToken);

        // Assert
        Assert.Equal(["first-revision"], page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_AfterTheResumeOfAReportedError_ReturnsTheEventAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await ReportAndResumeAsync(lab.Store, 1, cancellationToken);

        // Act
        var page = await PollFeedAsync(lab.Store, "{}", 10, cancellationToken);

        // Assert
        Assert.Contains(ScimPushOrderingValues.PushLab.Independent.Id, page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task ResumeAsync_SecondReportedErrorOfOnePolledEvent_ResumesItAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await ReportAndResumeAsync(lab.Store, 1, cancellationToken);
        await ReportErrorAsync(lab.Store, cancellationToken);

        // Act
        var resumed = await ResumeIndependentAsync(
            lab.Store,
            ScimPushOrderingValues.PushLab.RepairEvidence,
            cancellationToken);

        // Assert
        Assert.True(resumed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ResumeAsync_ReportedErrorWithoutRepairEvidence_KeepsTheEventHeld(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await ReportErrorAsync(lab.Store, cancellationToken);

        // Act
        var resumed = await ResumeIndependentAsync(lab.Store, null, cancellationToken);

        // Assert
        Assert.False(resumed);
        Assert.DoesNotContain(
            ScimPushOrderingValues.PushLab.Independent.Id,
            (await PollFeedAsync(lab.Store, "{}", 10, cancellationToken)).Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task ResumeAsync_EventAPushAttemptStopped_LeavesItToThePushResume(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.FirstWorker.FinishAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Policy,
            await lab.ArrangeActiveAsync(),
            ScimPushResult.Blocked,
            null,
            cancellationToken);

        // Act
        var resumed = await lab.Store.ResumeAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.First.Id,
            (_, _, _) => Task.FromResult<Guid?>(ScimPushOrderingValues.PushLab.RepairEvidence),
            cancellationToken);

        // Assert
        Assert.False(resumed);
    }

    private static Task<ScimSetPollPage> PollFeedAsync(
        IScimSetStore store,
        string request,
        int maximum,
        CancellationToken cancellationToken
    ) => store.PollAsync(
        ScimPushOrderingValues.PushLab.Feed,
        ScimSetPoll.Read(Encoding.UTF8.GetBytes(request)),
        maximum,
        IScimSetStore.DefaultMaximumBytes,
        item => item.Id,
        cancellationToken);

    /// <summary>Stages two changes of one subject after the lab items.</summary>
    private static async Task StageSubjectChangesAsync(
        IScimSetStore store,
        CancellationToken cancellationToken
    )
    {
        foreach (var id in new[] { "first-change", "second-change" })
        {
            await store.StageAsync(
                ScimPushOrderingValues.PushLab.Feed,
                false,
                new ScimSetItem(id, [7], SubjectUri: "/Users/7"),
                PushLab.Digest,
                cancellationToken);
        }
    }

    /// <summary>Polls the independent lab item and reports it back as an error.</summary>
    private static async Task ReportErrorAsync(
        IScimSetStore store,
        CancellationToken cancellationToken
    )
    {
        await PollFeedAsync(store, "{}", 10, cancellationToken);
        await PollFeedAsync(
            store,
            "{\"setErrs\":{\"independent\":{\"err\":\"invalid_request\",\"description\":\"Invalid event\"}}}",
            10,
            cancellationToken);
    }

    /// <summary>Reports the independent lab item as an error and resumes it with evidence the given times.</summary>
    private static async Task ReportAndResumeAsync(
        IScimSetStore store,
        int cycles,
        CancellationToken cancellationToken
    )
    {
        for (var cycle = 0; cycle < cycles; cycle++)
        {
            await ReportErrorAsync(store, cancellationToken);
            if (!await ResumeIndependentAsync(store, ScimPushOrderingValues.PushLab.RepairEvidence, cancellationToken))
            {
                throw new InvalidOperationException("The reported error was not resumed.");
            }
        }
    }

    private static Task<bool> ResumeIndependentAsync(
        IScimSetStore store,
        Guid? evidence,
        CancellationToken cancellationToken
    ) => store.ResumeAsync(
        ScimPushOrderingValues.PushLab.Feed,
        ScimPushOrderingValues.PushLab.Independent.Id,
        (_, _, _) => Task.FromResult(evidence),
        cancellationToken);
}
