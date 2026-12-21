namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    private static readonly Mapping s_hostRowMapping = new((context, _, profile, _) =>
    {
        context.Users.Add(new LocalUser { Name = NameOf(profile) });
        return Task.FromResult(true);
    });

    private static readonly Mapping s_failingMapping = new((context, _, _, _) =>
    {
        context.Users.Add(new LocalUser { Name = "orphan" });
        throw new InvalidOperationException("Mapping failed");
    });

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_MappingThatRevokesARequiredReceiptField_Returns403AndRollsBackEveryRow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var revoked = false;
        var store = CreateStore(
            rig.Db,
            new Mapping((context, _, profile, _) =>
            {
                context.Users.Add(new LocalUser { Name = NameOf(profile) });
                revoked = true;

                return Task.FromResult(true);
            }));

        var scope = EfScimStoreValues.Scope.WithReadPolicy((_, path) => path != "meta.version" || !revoked);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateGroupAsync(
            scope,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.True(revoked);
        await using var persisted = Context(rig.Database, rig.Connection);
        Assert.False(await persisted.Users.AnyAsync(TestCancellationToken));
        Assert.False(
            await persisted
                .Set<ScimResourceRecord>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await persisted
                .Set<ScimIdentityReservation>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await persisted
                .Set<ScimJournalEntry>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("id")]
    [DatabaseLines("meta")]
    [DatabaseLines("meta.resourceType")]
    [DatabaseLines("meta.created")]
    [DatabaseLines("meta.lastModified")]
    [DatabaseLines("meta.version")]
    public async Task GetGroupAsync_RequiredReceiptFieldHidden_ReturnsNull(
        int databaseLevel,
        int efLevel,
        string path
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken);

        // Act
        var read = await rig.Store.GetGroupAsync(
            EfScimStoreValues.Scope.WithReadPolicy((_, field) => field != path),
            created.Id,
            TestCancellationToken);

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroupAsync_HiddenIdUnderDisclosedObjectDenial_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => rig.Store.GetGroupAsync(
            EfScimStoreValues.DisclosedDenial,
            created.Id,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroupAsync_UnknownIdUnderDisclosedObjectDenial_ReturnsNull(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken);

        // Act
        var read = await rig.Store.GetGroupAsync(EfScimStoreValues.DisclosedDenial, "unknown", TestCancellationToken);

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_HostMapping_CommitsTheHostRowWithTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        await CreateStore(rig.Db, s_hostRowMapping)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("IT"), TestCancellationToken);

        // Assert
        Assert.Equal("IT", (await rig.Db.Users.SingleAsync(TestCancellationToken)).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_FailingHostMapping_ThrowsAndLeavesAnEmptyTrackerAndNoNewRow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await CreateStore(rig.Db, s_hostRowMapping)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("IT"), TestCancellationToken);

        rig.Db.ChangeTracker.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(rig.Db, s_failingMapping)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("Sales"), TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(rig.Db.ChangeTracker.Entries());
        Assert.Equal(1, await rig.Db.Users.CountAsync(TestCancellationToken));
        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimIdentityReservation>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroupAsync_ContextReusedAfterAFailedHostMapping_ReturnsTheMappedGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var mapped = await CreateStore(rig.Db, s_hostRowMapping)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("IT"), TestCancellationToken);

        rig.Db.ChangeTracker.Clear();
        _ = await Record.ExceptionAsync(() => CreateStore(rig.Db, s_failingMapping)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("Sales"), TestCancellationToken));

        // Act
        var read = await CreateStore(rig.Db)
            .GetGroupAsync(EfScimStoreValues.Scope, mapped.Id, TestCancellationToken);

        // Assert
        Assert.Equal(mapped, read);
    }

    [Theory]
    [DatabaseLines("replace-field")]
    [DatabaseLines("detach-journal")]
    [DatabaseLines("early-save")]
    [DatabaseLines("early-commit")]
    public async Task CreateGroupAsync_MappingThatTampersOrCommitsEarly_ThrowsAndStoresNothing(
        int databaseLevel,
        int efLevel,
        string action
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var mapper = new Mapping((context, _, _, cancellationToken) => TamperAsync(context, action, cancellationToken));

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(rig.Db, mapper)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("IT"), TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(
            0,
            await rig
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            0,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            0,
            await rig
                .Db
                .Set<ScimIdentityReservation>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_MappingThatCancelsTheOperation_ThrowsAndCommitsNoIdentityOrHostRow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        var mapping = new Mapping((context, _, _, _) =>
        {
            context.Users.Add(new LocalUser { Name = "pending" });

            // WHY: The callback runs during an operation this method awaits, before cancellation is disposed.
            // ReSharper disable once AccessToDisposedClosure
            cancellation.Cancel();

            return Task.CompletedTask;
        });

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(rig.Db, mapping)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("IT"), cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(
            0,
            await rig
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(0, await rig.Db.Users.CountAsync(TestCancellationToken));
        Assert.Equal(
            0,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    private static string NameOf(
        ScimStoredResource profile
    ) => profile.DisplayName ?? throw new InvalidOperationException("The mapped resource has no display name.");

    /// <summary>
    /// Replaces an approved field, detaches the journal entry, saves early or commits early inside a mapping.
    /// </summary>
    private static async Task TamperAsync(
        HostContext context,
        string action,
        CancellationToken cancellationToken
    )
    {
        switch (action)
        {
            case "replace-field":
                context
                    .ChangeTracker
                    .Entries<ScimResourceRecord>()
                    .Single()
                    .Property(row => row.DisplayName)
                    .CurrentValue = "Tampered";

                break;
            case "detach-journal":
                context
                    .ChangeTracker
                    .Entries<ScimJournalEntry>()
                    .Single()
                    .State = EntityState.Detached;

                break;
            case "early-save":
                await context.SaveChangesAsync(cancellationToken);
                break;
            case "early-commit":
                var transaction = context.Database.CurrentTransaction
                    ?? throw new InvalidOperationException("The mapping runs outside the store transaction.");

                await transaction.CommitAsync(cancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }
}
