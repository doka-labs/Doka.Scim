using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A change without a Full form: the agreement of the feed decides between a Notice, a visible block and a refused
///     write, and only an authorized correction issues the first event later.
/// </summary>
public abstract partial class ScimChannelFeedSpecification<TServer>
{
    private const string PatchNotice = "urn:ietf:params:scim:event:prov:patch:notice";

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_UnrepresentableForAFullOnlyFeed_StoresAVisibleBlockWithTheWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.WithholdTheTitle();
        lab.Publish(ScimPublicationMode.Full);

        // Act
        await lab.PatchAsync(id, TitlePatch);

        // Assert
        var written = await lab.ReadAsync(id);
        var block = Assert.Single(await lab.BlocksAsync(FeedLab.AllFeed));
        Assert.Equal("Manager", Text(written.Resource, "title"));
        Assert.Equal(("unrepresentable", written.Revision), (block.Reason, block.Revision));
        Assert.Single(await lab.EventsAsync(FeedLab.AllFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_UnrepresentableForACombinedFeed_SendsANoticeWithoutTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.WithholdTheTitle();

        // Act
        await lab.PatchAsync(id, TitlePatch);

        // Assert
        var claims = (await lab.EventsAsync(FeedLab.AllFeed))[1];
        Assert.Equal(PatchNotice, EventUris(claims.GetProperty("events")));
        Assert.DoesNotContain("Manager", claims.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(await lab.BlocksAsync(FeedLab.AllFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_UnrepresentableForAStrictFeed_RefusesTheWriteWithoutATrace(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.WithholdTheTitle();
        lab.Publish(ScimPublicationMode.Full, strict: true);
        var before = await lab.ReadAsync(id);

        // Act
        var failure = await Record.ExceptionAsync(() => lab.PatchAsync(id, TitlePatch));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
        var after = await lab.ReadAsync(id);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal("Engineer", Text(after.Resource, "title"));
        Assert.Empty(await lab.BlocksAsync(FeedLab.AllFeed));
        Assert.Equal(1, await lab.PublicationsAsync(FeedLab.AllFeed));
    }

    // WHY: The agreement of the moment decides each write. A strict agreement must not outlive its withdrawal, and an
    // earlier refusal must not leave anything that disturbs the next write.
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_StrictAgreementWithdrawnAfterARefusal_CommitsTheSameChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.WithholdTheTitle();
        lab.Publish(ScimPublicationMode.Full, strict: true);
        await ArrangeRefusalAsync(() => lab.PatchAsync(id, TitlePatch));
        lab.Publish(ScimPublicationMode.Full);

        // Act
        await lab.PatchAsync(id, TitlePatch);

        // Assert
        Assert.Equal("Manager", Text((await lab.ReadAsync(id)).Resource, "title"));
        Assert.Single(await lab.BlocksAsync(FeedLab.AllFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_CommitOfABlockedChangeFails_KeepsNeitherTheWriteNorTheBlock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimTransientCommitFailure(ScimTransientCommitFailure.ProvisioningWrite) { Armed = false };
        await using var lab = await FeedLab.StartAsync(database, cancellationToken, failure);
        var id = await lab.CreateAsync(Alice);
        lab.WithholdTheTitle();
        lab.Publish(ScimPublicationMode.Full);
        failure.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => lab.PatchAsync(id, TitlePatch));

        // Assert
        failure.Armed = false;
        Assert.NotNull(error);
        Assert.Equal("Engineer", Text((await lab.ReadAsync(id)).Resource, "title"));
        Assert.Empty(await lab.BlocksAsync(FeedLab.AllFeed));
        Assert.Equal(1, await lab.PublicationsAsync(FeedLab.AllFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RepeatedAfterAFailedCommit_StoresTheWriteWithOneBlock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimTransientCommitFailure(ScimTransientCommitFailure.ProvisioningWrite) { Armed = false };
        await using var lab = await FeedLab.StartAsync(database, cancellationToken, failure);
        var id = await lab.CreateAsync(Alice);
        lab.WithholdTheTitle();
        lab.Publish(ScimPublicationMode.Full);
        failure.Armed = true;
        await ArrangeRefusalAsync(() => lab.PatchAsync(id, TitlePatch));
        failure.Armed = false;

        // Act
        await lab.PatchAsync(id, TitlePatch);

        // Assert
        Assert.Equal("Manager", Text((await lab.ReadAsync(id)).Resource, "title"));
        Assert.Single(await lab.BlocksAsync(FeedLab.AllFeed));
    }

    // WHY: The event is late, not the change. The first event names the original transaction and time of the change and
    // a later time of issue. https://www.rfc-editor.org/rfc/rfc9967#section-2.2
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ResumeAsync_CorrectedBlockAfterARestart_IssuesTheEventOfTheOriginalChange(
        int databaseLevel,
        int efLevel,
        bool manual
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var block = await ArrangeBlockAsync(lab);
        lab.AllowCorrection(manual);
        lab.Advance(TimeSpan.FromHours(2));
        await lab.RestartAsync();

        // Act
        var released = await lab.ResumeAsync(FeedLab.AllFeed, manual);

        // Assert
        Assert.Equal(1, released);
        Assert.Empty(await lab.BlocksAsync(FeedLab.AllFeed));
        var claims = (await lab.EventsAsync(FeedLab.AllFeed))[1];
        Assert.Equal(PatchNotice, EventUris(claims.GetProperty("events")));
        Assert.Equal(block.Transaction, Text(claims, "txn"));
        var occurred = (block.Occurred.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (decimal)TimeSpan.TicksPerSecond;

        Assert.Equal(
            occurred,
            claims
                .GetProperty("toe")
                .GetDecimal());

        Assert.True(
            claims
                .GetProperty("iat")
                .GetDecimal()
            >= decimal.Floor(occurred) + 7200m);
    }

    [Theory]
    [DatabaseLines]
    public async Task ResumeAsync_AutomaticPassOverAManualCorrection_KeepsTheBlock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        await ArrangeBlockAsync(lab);
        lab.AllowCorrection(true);

        // Act
        var released = await lab.ResumeAsync(FeedLab.AllFeed, false);

        // Assert
        Assert.Equal(0, released);
        Assert.Single(await lab.BlocksAsync(FeedLab.AllFeed));
    }

    // WHY: The pass cannot know whether a commit without an answer reached the database. The next pass reads the state
    // again, so that the change gets exactly one event in both cases.
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ResumeAsync_ReleaseCommitWithoutConfirmation_IssuesOneEventAfterTheNextPass(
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
        var block = await ArrangeBlockAsync(lab);
        lab.AllowCorrection(false);
        failure.Armed = true;
        var error = await Record.ExceptionAsync(() => lab.ResumeAsync(FeedLab.AllFeed, false));
        failure.Armed = false;

        // Act
        var released = await lab.ResumeAsync(FeedLab.AllFeed, false);

        // Assert
        Assert.NotNull(error);
        Assert.Equal(
            committed
                ? 0
                : 1,
            released);

        Assert.Empty(await lab.BlocksAsync(FeedLab.AllFeed));
        var events = await lab.EventsAsync(FeedLab.AllFeed);
        Assert.Equal(2, events.Count);
        Assert.Equal(block.Transaction, Text(events[1], "txn"));
    }

    // WHY: A Notice only says what changed. The recipient reads the resource later, under the right it has at that
    // time and in the state the resource has at that time.
    [Theory]
    [DatabaseLines]
    public async Task GetAsync_AfterANoticeWithANarrowedRightAndALaterChange_ReturnsTheCurrentReadableState(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.Publish(ScimPublicationMode.Notice);
        await lab.PatchAsync(id, TitlePatch);
        var notice = (await lab.EventsAsync(FeedLab.AllFeed))[^1];
        await lab.PatchAsync(id, NickNamePatch);

        // Act
        var view = await lab.ReadAsClientAsync(lab.Narrow, id);

        // Assert
        Assert.Contains("title", notice.GetRawText(), StringComparison.Ordinal);
        Assert.False(view.TryGetProperty("title", out _));
        Assert.Equal(
            "Al",
            view
                .GetProperty("nickName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ResumeAsync_RecoveryGrantWithdrawnBeforeThePass_KeepsTheBlock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        await ArrangeBlockAsync(lab);
        lab.AllowCorrection(false);
        lab.WithdrawRecovery();

        // Act
        var failure = await Record.ExceptionAsync(() => lab.ResumeAsync(FeedLab.AllFeed, false));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.NotFound,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Single(await lab.BlocksAsync(FeedLab.AllFeed));
    }

    // WHY: The correction names the agreement that the host approved. A grant that ends while the pass runs must stop
    // the release, not only the next pass.
    [Theory]
    [DatabaseLines]
    public async Task ResumeAsync_RecoveryGrantWithdrawnDuringThePass_KeepsTheBlock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        await ArrangeBlockAsync(lab);
        lab.AllowCorrection(false);
        lab.OnCorrection(lab.WithdrawRecovery);

        // Act
        var stopped = await Record.ExceptionAsync(() => lab.ResumeAsync(FeedLab.AllFeed, false));

        // Assert
        Assert.NotNull(stopped);
        Assert.Single(await lab.BlocksAsync(FeedLab.AllFeed));
    }

    // WHY: A stored original keeps the form that the agreement had at its change. The next change gets the new form.
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ModeChangedWithAPendingEvent_LeavesThePendingEventUnchanged(
        int databaseLevel,
        int efLevel,
        bool startsWithNotices
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var (first, second) = startsWithNotices
            ? (ScimPublicationMode.Notice, ScimPublicationMode.Full)
            : (ScimPublicationMode.Full, ScimPublicationMode.Notice);

        var id = await lab.CreateAsync(Alice);
        lab.Publish(first);
        await lab.PatchAsync(id, TitlePatch);
        lab.Publish(second);
        await lab.RestartAsync();

        // Act
        await lab.PatchAsync(id, NickNamePatch);

        // Assert
        var uris = (await lab.EventsAsync(FeedLab.AllFeed))
            .Skip(1)
            .Select(claims => EventUris(claims.GetProperty("events")))
            .ToArray();

        Assert.Equal(
            startsWithNotices
                ? [PatchNotice, PatchFull]
                : [PatchFull, PatchNotice],
            uris);
    }

    private static async Task ArrangeRefusalAsync(
        Func<Task> write
    )
    {
        if (await Record.ExceptionAsync(write) is null)
        {
            throw new InvalidOperationException("The arranged write was not refused.");
        }
    }

    /// <summary>Creates a user and blocks its next change on the Full-only feed.</summary>
    private static async Task<ScimPublicationBlock> ArrangeBlockAsync(
        FeedLab lab
    )
    {
        var id = await lab.CreateAsync(Alice);
        lab.WithholdTheTitle();
        lab.Publish(ScimPublicationMode.Full);
        await lab.PatchAsync(id, TitlePatch);

        return (await lab.BlocksAsync(FeedLab.AllFeed)).Single();
    }
}
