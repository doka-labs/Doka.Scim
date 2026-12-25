namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines(EntityState.Modified)]
    [DatabaseLines(EntityState.Deleted)]
    public async Task SaveChangesAsync_HostChangesATrackedEntry_IsRefusedAndKeepsTheEntry(
        int databaseLevel,
        int efLevel,
        EntityState change
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        await rig
            .Store()
            .CreateUserAsync(ScimJournalValues.AuditScope, new ScimUserCreate("kept"), TestCancellationToken);

        await using var host = new DbContext(rig.Options);
        var entry = host.Entry(
            await host
                .Set<ScimJournalEntry>()
                .AsTracking()
                .SingleAsync(TestCancellationToken));

        entry.State = change;

        // Act
        var error = await Record.ExceptionAsync(() => host.SaveChangesAsync(TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_PolicyShortenedToThirtyDays_RemovesTheOlderEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        run.Clock.Advance(TimeSpan.FromDays(30));
        await run.Journal.SetRetentionAsync(ScimJournalValues.AuditScope, TimeSpan.FromDays(30), TestCancellationToken);

        // Act
        var removed = await run.Journal.PurgeDueAsync(10, TestCancellationToken);

        // Assert
        var remaining = await run
            .Context
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal((1, "other"), (removed, remaining.SourceId));
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(-1)]
    public async Task SetRetentionAsync_PeriodThatIsNotPositive_IsRefused(
        int databaseLevel,
        int efLevel,
        int days
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => run.Journal.SetRetentionAsync(
            ScimJournalValues.AuditScope,
            TimeSpan.FromDays(days),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            "retention",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);

        Assert.Equal(
            TimeSpan.FromDays(90),
            (await run.Journal.GetRetentionAsync(ScimJournalValues.AuditScope, TestCancellationToken)).Retention);
    }

    // WHY: Two cleanup instances and one writer share the inventory row of the source; each must see what the others
    // committed, or an entry is counted twice or a fresh one is lost.
    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_TwoInstancesBesideAWriter_RemovesEveryExpiredEntryOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        await CreateUsersAsync(rig.Store(), "expired", 8);
        rig.Clock.Advance(TimeSpan.FromDays(90));
        await using var first = OpenSeparate(rig);
        await using var second = OpenSeparate(rig);
        await using var writer = OpenSeparate(rig);

        // Act
        var writing = CreateFreshUsersAsync(StoreOn(rig, writer));
        var removed = await Task.WhenAll(PurgeAllAsync(rig, first), PurgeAllAsync(rig, second));
        await writing;

        // Assert
        var remaining = await rig
            .Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Select(entry => entry.ChangedUtcTicks)
            .ToListAsync(TestCancellationToken);

        var status = await rig
            .Journal(rig.Store(), new AuditPolicy())
            .GetRetentionAsync(ScimJournalValues.AuditScope, TestCancellationToken);

        Assert.Equal((8, 8L), (removed.Sum(), status.ExpiredRemoved));
        Assert.Equal(4, remaining.Count);
        Assert.All(
            remaining,
            ticks => Assert.Equal(
                rig.Clock.GetUtcNow()
                    .UtcTicks,
                ticks));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_SameSourceNameInAnotherTenant_ReturnsNoEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var user = await rig
            .Store()
            .CreateUserAsync(ScimJournalValues.AuditScope, new ScimUserCreate("private"), TestCancellationToken);

        // Act
        var page = await rig
            .Journal(rig.Store(), new AuditPolicy())
            .ReadAsync(
                ScimJournalValues.OtherTenant,
                "User",
                user.Id,
                0,
                10,
                null,
                null,
                TestCancellationToken);

        // Assert
        Assert.Empty(page.Entries);
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAsync_SameSourceNameInAnotherTenant_KeepsTheEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var user = await rig
            .Store()
            .CreateUserAsync(ScimJournalValues.AuditScope, new ScimUserCreate("private"), TestCancellationToken);

        // Act
        var erased = await rig
            .Journal(rig.Store(), new AuditPolicy())
            .EraseAsync(ScimJournalValues.OtherTenant, "User", user.Id, 10, TestCancellationToken);

        // Assert
        Assert.Equal(0, erased);
        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_ShorterRetentionOfAnotherTenant_RemovesOnlyTheEntryOfThatTenant(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var store = rig.Store();
        foreach (var scope in new[] { ScimJournalValues.AuditScope, ScimJournalValues.OtherTenant })
        {
            await store.CreateUserAsync(scope, new ScimUserCreate("private"), TestCancellationToken);
        }

        var journal = rig.Journal(store, new AuditPolicy());
        await journal.SetRetentionAsync(ScimJournalValues.OtherTenant, TimeSpan.FromDays(1), TestCancellationToken);

        rig.Clock.Advance(TimeSpan.FromDays(1));

        // Act
        var removed = await journal.PurgeDueAsync(10, TestCancellationToken);

        // Assert
        var remaining = await rig
            .Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal((1, "tenant"), (removed, remaining.TenantId));
    }

    private static DbContext OpenSeparate(
        JournalRig rig
    ) => new(
        HostBuilder<DbContext>(rig.Database)
            .UseScimStore()
            .Options);

    private static EfScimStore<DbContext> StoreOn(
        JournalRig rig,
        DbContext context
    ) => new(context, new ScimUserNamePreparation(), rig.Clock, []);

    /// <summary>Creates users of the audited source.</summary>
    private static async Task CreateUsersAsync(
        EfScimStore<DbContext> store,
        string prefix,
        int count
    )
    {
        for (var index = 0; index < count; index++)
        {
            await store.CreateUserAsync(
                ScimJournalValues.AuditScope,
                new ScimUserCreate(prefix + index.ToString(CultureInfo.InvariantCulture)),
                TestCancellationToken);
        }
    }

    /// <summary>Runs one cleanup instance in batches of two until nothing is due.</summary>
    private static async Task<int> PurgeAllAsync(
        JournalRig rig,
        DbContext context
    )
    {
        var journal = new EfScimJournal<DbContext>(context, StoreOn(rig, context), new AuditPolicy(), rig.Clock);
        var removed = 0;
        while (true)
        {
            var batch = await RepeatWhileBusyAsync(() => journal.PurgeDueAsync(2, TestCancellationToken));
            if (batch == 0)
            {
                return removed;
            }

            removed += batch;
        }
    }

    private static async Task CreateFreshUsersAsync(
        EfScimStore<DbContext> store
    )
    {
        for (var number = 0; number < 4; number++)
        {
            var name = $"fresh{number}";
            await RepeatWhileBusyAsync(() => store.CreateUserAsync(
                ScimJournalValues.AuditScope,
                new ScimUserCreate(name),
                TestCancellationToken));
        }
    }

    /// <summary>
    /// Repeats a unit that a server engine rolled back in favor of a concurrent one, as a client or the journal
    /// worker does.
    /// </summary>
    private static async Task<TResult> RepeatWhileBusyAsync<TResult>(
        Func<Task<TResult>> unit
    )
    {
        while (true)
        {
            try
            {
                return await unit();
            }
            catch (EfScimStore<DbContext>.RolledBackInventoryConflict)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), TestCancellationToken);
            }
        }
    }
}
