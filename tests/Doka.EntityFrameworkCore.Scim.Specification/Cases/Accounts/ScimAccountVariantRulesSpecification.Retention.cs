using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_PolicyWithoutRetention_RemovesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1), Profile(1));
        await run.DeleteAsync(Hr, await CreateWithProfileAsync(run));
        lab.Clock.Now += TimeSpan.FromDays(10_000);
        var before = await RetainedAsync(lab);

        // Act
        var removed = await PurgeAsync(run);

        // Assert
        Assert.Equal(0, removed);
        Assert.Equal(before, await RetainedAsync(lab));
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_OnlyThePeriodOfEventsIsSet_KeepsTheEndedLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, "hr", [])
            {
                LinkedTenants = ["partner"],
                Retention = new ScimAccountRetention { Events = TimeSpan.FromDays(1) },
            });

        await run.DeleteAsync(Hr, await run.UserAsync(Hr, true));
        lab.Clock.Now += TimeSpan.FromDays(10_000);

        // Act
        await PurgeAsync(run);

        // Assert
        var retained = await RetainedAsync(lab);
        Assert.Equal((1, 0), (retained.Links, retained.Events));
    }

    [Theory]
    [DatabaseLines(29, 1, 2)]
    [DatabaseLines(30, 0, 0)]
    public async Task PurgeDueAsync_DeletedUser_RemovesLinkAndEventsAfterTheirPeriod(
        int databaseLevel,
        int efLevel,
        int days,
        int links,
        int events
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Retaining());
        await run.DeleteAsync(Hr, await run.UserAsync(Hr, true));
        lab.Clock.Now += TimeSpan.FromDays(days);

        // Act
        await PurgeAsync(run);

        // Assert
        var retained = await RetainedAsync(lab);
        Assert.Equal((links, events), (retained.Links, retained.Events));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PurgeDueAsync_ExistingUser_KeepsItsLiveOrDetachedLink(
        int databaseLevel,
        int efLevel,
        bool detached
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Retaining());
        var user = await run.UserAsync(Hr, true);
        if (detached)
        {
            await run.DetachAsync(Hr, user);
        }

        lab.Clock.Now += TimeSpan.FromDays(10_000);

        // Act
        await PurgeAsync(run);

        // Assert
        Assert.Equal(detached, (await run.InspectAsync(Hr, user)).Detached);
    }

    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(true, 1)]
    public async Task PurgeDueAsync_ReleasedProfileField_IsRemovedUnlessAnOverrideHoldsIt(
        int databaseLevel,
        int efLevel,
        bool overridden,
        int remaining
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        await CreateWithProfileAsync(first);
        if (overridden)
        {
            await OverrideFieldAsync(first, "Title", "\"manual\"");
        }

        var second = await lab.OpenAsync(Retaining(2), Profile(2, released: nameof(ScimLabAccount.Title)));

        await second.ReconcileAsync();
        lab.Clock.Now += TimeSpan.FromDays(31);

        // Act
        await PurgeAsync(second);

        // Assert
        Assert.Equal(
            remaining,
            await lab.ReadAsync(db => db
                .Set<ScimManagedProfileField>()
                .CountAsync(field => !field.Managed, TestCancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_MoreRowsThanTheLimit_RemovesThemInSeveralPasses(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Retaining());
        await run.DeleteAsync(Hr, await run.UserAsync(Hr, true));
        lab.Clock.Now += TimeSpan.FromDays(31);

        // Act
        int[] removed = [await PurgeAsync(run, 2), await PurgeAsync(run, 2), await PurgeAsync(run, 2)];

        // Assert
        Assert.Equal([2, 1, 0], removed);
    }

    [Theory]
    [DatabaseLines(true, ScimHttpStatusCodes.Conflict)]
    [DatabaseLines(false, ScimHttpStatusCodes.Conflict)]
    public async Task EraseLinkAsync_LinkOfAnExistingUser_Returns409(
        int databaseLevel,
        int efLevel,
        bool detached,
        int status
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        if (detached)
        {
            await run.DetachAsync(Hr, user);
        }

        var revision = (await run.InspectAsync(Hr, user)).Revision;

        // Act
        var error = await Record.ExceptionAsync(() => run.Admin.EraseLinkAsync(
            Hr,
            "app",
            user,
            revision,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            status,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseLinkAsync_LinkOfADeletedUser_RemovesOnlyThatLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        var partner = await run.UserAsync(Csv, true);
        await run.DeleteAsync(Hr, user);
        var revision = (await LinkRowAsync(lab, user)).Revision;

        // Act
        await run.Admin.EraseLinkAsync(Hr, "app", user, revision, TestCancellationToken);

        // Assert
        var link = await lab.ReadAsync(db => db
            .Set<ScimAccountLink>()
            .SingleAsync(TestCancellationToken));

        Assert.Equal(partner, link.UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAccountAsync_AccountWithALiveLink_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        await run.UserAsync(Hr, true);

        // Act
        var error = await Record.ExceptionAsync(() => run.Admin.EraseAccountAsync(
            Hr,
            "app",
            Main,
            1,
            100,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("erase-account")]
    [DatabaseLines("erase-link")]
    public async Task EraseAsync_ActorWithoutTheRight_RemovesNothing(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.DeleteAsync(Hr, user);
        lab.Host.Denied.Add(operation);
        var before = await RetainedAsync(lab);

        // Act
        var error = await Record.ExceptionAsync(() => operation == "erase-link"
            ? run.Admin.EraseLinkAsync(Hr, "app", user, 2, TestCancellationToken)
            : run.Admin.EraseAccountAsync(Hr, "app", Main, 2, 100, TestCancellationToken));

        // Assert
        Assert.IsType<UnauthorizedAccessException>(error);
        Assert.Equal(before, await RetainedAsync(lab));
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAccountAsync_DetachedUserThatStillExists_KeepsItsDetachDecision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.DetachAsync(Hr, user);

        // Act
        await run.Admin.EraseAccountAsync(Hr, "app", Main, 2, 100, TestCancellationToken);
        await run.StatusAsync(Hr, user, false);

        // Assert
        var state = await run.InspectAsync(Hr, user);
        Assert.Equal((true, null), (state.Detached, state.Account));
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAccountAsync_JournalAndOutboxErasedToo_RestoresNothingAfterARestart(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Policy(1), Profile(1));
        var user = await CreateWithProfileAsync(run, "private-title");
        await OverrideFieldAsync(run, "Title", "\"private-override\"");
        await run.DeleteAsync(Hr, user);
        await run.DeliverAsync();
        await EraseJournalAsync(lab, run, user);
        var steps = await EraseAccountInStepsAsync(lab, run);
        lab.Clock.Now += TimeSpan.FromDays(91);
        var restarted = await lab.OpenAsync(Policy(1), Profile(1));
        var received = lab.Recipient.Received.Count;

        // Act
        await restarted.DeliverAsync();

        // Assert
        Assert.True(steps > 1);
        Assert.Equal(received, lab.Recipient.Received.Count);
        Assert.Equal((0, 0, 0), await RetainedAsync(lab));
        Assert.Equal(
            0,
            await lab.ReadAsync(db => db
                .Set<ScimAccountRecord>()
                .CountAsync(TestCancellationToken)));

        Assert.DoesNotContain(
            await lab.ReadAsync(db => db
                .Set<ScimDeliveryMessage>()
                .Select(row => row.Payload)
                .ToListAsync(TestCancellationToken)),
            payload => payload?.Contains("private-", StringComparison.Ordinal) == true);
    }

    private static async Task<int> EraseAccountInStepsAsync(
        ScimAccountLab lab,
        ScimAccountLabRun run
    )
    {
        var revision = await lab.ReadAsync(db => db
            .Set<ScimAccountRecord>()
            .Select(row => row.Revision)
            .SingleAsync(TestCancellationToken));

        var steps = 0;
        ScimAccountErasure erased;
        do
        {
            erased = await run.Admin.EraseAccountAsync(Hr, "app", Main, revision, 2, TestCancellationToken);
            steps++;
        } while (!erased.Completed);

        return steps;
    }

    private static Task<int> PurgeAsync(
        ScimAccountLabRun run,
        int maximumRows = 100
    ) => run
        .Services
        .GetRequiredService<IScimAccountDataMaintenance>()
        .PurgeDueAsync(maximumRows, TestCancellationToken);

    /// <summary>Counts the rows that the retention rules cover.</summary>
    private static Task<(int Links, int Events, int Fields)> RetainedAsync(
        ScimAccountLab lab
    ) => lab.ReadAsync(async db => (await db
        .Set<ScimAccountLink>()
        .CountAsync(TestCancellationToken), await db
        .Set<ScimAccountEvent>()
        .CountAsync(TestCancellationToken), await db
        .Set<ScimManagedProfileField>()
        .CountAsync(TestCancellationToken)));

    private static ScimAccountPolicy Retaining(
        long generation = 1
    ) => new("tenant", "app", generation, "hr", [])
    {
        LinkedTenants = ["partner"],
        Retention = new ScimAccountRetention
        {
            EndedLinks = TimeSpan.FromDays(30),
            Events = TimeSpan.FromDays(30),
            ReleasedProfileFields = TimeSpan.FromDays(30),
        },
    };
}
