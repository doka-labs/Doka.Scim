using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountDeletionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MembersOfBothSources_ProjectTheirCombinedRights(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimAccountDeletionMarker.Preserve);

        await leading.ArrangeAsync(LeadingStage.LeadMembers);

        // Act
        await MembersAsync(leading.Store, ScimAccountDeletionValues.CsvScope, leading.CsvGroup, leading.Second);

        // Assert
        Assert.Equal(["common", "one", "two"], await RightsAsync(leading.Db));
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task DeleteAsync_LeadingSource_HidesTheUserAndMarksItsLinkDeleted(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.Overridden);

        // Act
        await leading.DeleteLeaderAsync();

        // Assert
        var (current, admin) = leading.ReadServices();
        Assert.Null(
            await current.GetUserAsync(ScimAccountDeletionValues.LeadScope, leading.First, TestCancellationToken));

        var link = await admin.InspectAsync(
            ScimAccountDeletionValues.LeadScope,
            "app",
            leading.First,
            TestCancellationToken);

        Assert.NotNull(link);
        Assert.True(link.Deleted);
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task DetachAsync_DeletedLink_ReturnsItsRevisionAndLeavesTheLinkUnchanged(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.LeaderDeleted);
        var (_, admin) = leading.ReadServices();
        var deletedLink =
            await admin.InspectAsync(ScimAccountDeletionValues.LeadScope, "app", leading.First, TestCancellationToken)
            ?? throw new InvalidOperationException("The deleted link is missing.");

        // Act
        var revision = await admin.DetachAsync(
            ScimAccountDeletionValues.LeadScope,
            "app",
            leading.First,
            deletedLink.Revision,
            TestCancellationToken);

        // Assert
        Assert.Equal(deletedLink.Revision, revision);
        Assert.Equal(
            deletedLink,
            await admin.InspectAsync(ScimAccountDeletionValues.LeadScope, "app", leading.First, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task DeleteAsync_LeadingSource_HandsTheHostTheDeletionOriginAndOperationOfTheJournal(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.Overridden);

        // Act
        await leading.DeleteLeaderAsync();

        // Assert
        var deletion = await leading
            .Read
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(
                entry => entry.ResourceId == leading.First && entry.Operation == "delete",
                TestCancellationToken);

        var handed = Assert.IsType<ScimAccountProjection>(leading.Host.LastDeletion);
        Assert.Equal(
            new ScimAccountDeletionOrigin(ScimAccountDeletionValues.LeadScope.SourceId, leading.First),
            handed.DeletionOrigin);

        Assert.Equal((deletion.OperationId, deletion.ChangedUtcTicks), (handed.OperationId, handed.Changed.UtcTicks));
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task DeleteAsync_LeadingSource_LeavesTheOtherSourcesUserActiveWithoutDeletionData(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.Overridden);

        // Act
        await leading.DeleteLeaderAsync();

        // Assert
        var (current, _) = leading.ReadServices();
        var csv = await current.GetAsync(
            ScimAccountDeletionValues.CsvScope,
            ScimIdentityResourceTypes.User,
            leading.Second,
            TestCancellationToken);

        Assert.NotNull(csv);
        Assert.True(
            csv
                .Resource
                .GetProperty("active")
                .GetBoolean());

        Assert.False(csv.Resource.TryGetProperty("deletedAt", out _));
        Assert.False(csv.Resource.TryGetProperty("deletionOrigin", out _));
        Assert.DoesNotContain(leading.First, csv.Resource.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task DeleteAsync_LeadingSource_KeepsTheOtherSourcesRightsAndTheLocalStatusOverride(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.Overridden);

        // Act
        await leading.DeleteLeaderAsync();

        // Assert
        Assert.Equal(["common", "two"], await RightsAsync(leading.Read));
        var (_, admin) = leading.ReadServices();
        var remaining = await admin.InspectAsync(
            ScimAccountDeletionValues.CsvScope,
            "app",
            leading.Second,
            TestCancellationToken);

        Assert.NotNull(remaining);
        Assert.Equal((false, true), (remaining.DesiredActive, remaining.LocalStatusOverride));
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve, false)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion, false)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion, true)]
    public async Task DeleteAsync_LeadingSource_DeactivatesKeepsLocalGrantAndLockAndMarksOnlyOnSourceDeletion(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker,
        bool marked
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.Overridden);

        // Act
        await leading.DeleteLeaderAsync();

        // Assert
        var persisted = await leading.ReadAccountAsync();
        Assert.Equal(
            (true, false, true, marked),
            (persisted.LocalGrant, persisted.Effective, persisted.SecurityLocked, persisted.DeletedAtTicks.HasValue));
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve, false)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion, true)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion, true)]
    public async Task DeleteAsync_LastSource_RemovesEveryRightKeepsTheLocalGrantAndMarksUnlessPreserved(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker,
        bool marked
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.LeaderDeleted);

        // Act
        await leading.DeleteCsvAsync();

        // Assert
        var final = await leading.ReadAccountAsync();
        Assert.Equal((true, false, marked), (final.LocalGrant, final.Effective, final.DeletedAtTicks.HasValue));
        Assert.Empty(await RightsAsync(leading.Read));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastSourceAfterASourceDeletionMarker_KeepsTheFirstMarkerAndItsOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimAccountDeletionMarker.OnSourceDeletion);

        await leading.ArrangeAsync(LeadingStage.LeaderDeleted);
        var first = await leading.ReadAccountAsync();

        // Act
        await leading.DeleteCsvAsync();

        // Assert
        var final = await leading.ReadAccountAsync();
        Assert.Equal((first.DeletedAtTicks, first.MarkerOperation), (final.DeletedAtTicks, final.MarkerOperation));
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task DeleteAsync_AlreadyDeletedUser_Returns404AndKeepsTheMarkerWithoutAnOwnershipAttempt(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.CsvDeleted);
        var final = await leading.ReadAccountAsync();

        // Act
        var error = await Record.ExceptionAsync(leading.DeleteCsvAsync);

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(final.DeletedAtTicks, (await leading.ReadAccountAsync()).DeletedAtTicks);
        Assert.Equal(0, leading.Host.OwnershipAttempts);
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task CreateUserAsync_SameUserAfterTheFinalDeletionWithoutAutomaticBinding_GetsANewUnboundIdentity(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.CsvDeleted);
        leading.Host.AllowAutomaticBinding = false;
        var (store, admin) = leading.ReadServices();

        // Act
        var replacement = await store.CreateUserAsync(
            ScimAccountDeletionValues.CsvScope,
            new ScimUserCreate("same", Active: true),
            TestCancellationToken);

        // Assert
        Assert.NotEqual(leading.Second, replacement.Id);
        var unbound = await admin.InspectAsync(
            ScimAccountDeletionValues.CsvScope,
            "app",
            replacement.Id,
            TestCancellationToken);

        Assert.NotNull(unbound);
        Assert.Null(unbound.Account);
    }

    [Theory]
    [DatabaseLines(ScimAccountDeletionMarker.Preserve)]
    [DatabaseLines(ScimAccountDeletionMarker.OnFinalDeletion)]
    [DatabaseLines(ScimAccountDeletionMarker.OnSourceDeletion)]
    public async Task LinkAsync_ReplacementToTheDeletedAccount_KeepsItsDeletionMarker(
        int databaseLevel,
        int efLevel,
        ScimAccountDeletionMarker marker
    )
    {
        // Arrange
        await using var leading = await LeadingSource.StartAsync(Server, databaseLevel, efLevel, marker);
        await leading.ArrangeAsync(LeadingStage.Replaced);
        var final = await leading.ReadAccountAsync();
        var (_, admin) = leading.ReadServices();
        var unbound =
            await admin.InspectAsync(
                ScimAccountDeletionValues.CsvScope,
                "app",
                leading.Replacement,
                TestCancellationToken)
            ?? throw new InvalidOperationException("The replacement has no link.");

        // Act
        await admin.LinkAsync(
            ScimAccountDeletionValues.CsvScope,
            "app",
            leading.Replacement,
            ScimAccountDeletionValues.OwnedAccount,
            unbound.Revision,
            TestCancellationToken);

        // Assert
        var relinked = await leading.ReadAccountAsync();
        Assert.Equal(
            (final.DeletedAtTicks, final.MarkerOperation),
            (relinked.DeletedAtTicks, relinked.MarkerOperation));
    }

    private enum LeadingStage
    {
        Created,
        LeadMembers,
        CsvMembers,
        Overridden,
        LeaderDeleted,
        CsvDeleted,
        Replaced,
    }

    /// <summary>
    /// One local account with a local grant, linked from a user of the leading IdP source and from a user of a CSV
    /// source; each source maps its group to one own right and to a common right.
    /// </summary>
    private sealed class LeadingSource : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly AccountsDb _read;
        private LeadingStage _stage = LeadingStage.Created;

        private LeadingSource(
            ScimTestDatabase database,
            DbContextOptions<AccountsDb> options,
            AccountsDb db,
            ScimAccountPolicy policy,
            string idpGroup,
            string csvGroup
        )
        {
            _database = database;
            Options = options;
            Db = db;
            Policy = policy;
            IdpGroup = idpGroup;
            CsvGroup = csvGroup;
            (Store, Administration) = Services(db, policy, Host);
            _read = new AccountsDb(options);
        }

        private DbContextOptions<AccountsDb> Options { get; }

        internal AccountsDb Db { get; }

        internal AccountsDb Read => _read;

        private ScimAccountPolicy Policy { get; }

        internal AccountHost Host { get; } = new();

        internal EfScimStore<AccountsDb> Store { get; }

        private ScimAccountAdministration<AccountsDb> Administration { get; }

        private string IdpGroup { get; }

        internal string CsvGroup { get; }

        internal string First { get; private set; } = string.Empty;

        internal string Second { get; private set; } = string.Empty;

        internal string Replacement { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await _read.DisposeAsync();
            await Db.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<LeadingSource> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            ScimAccountDeletionMarker marker
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var options = CreateOptions(database);
            var db = new AccountsDb(options);
            await InitializeAsync(db, localGrant: true);
            var bare = new EfScimStore<AccountsDb>(db, new ScimUserNamePreparation(), TimeProvider.System, []);
            var idpGroup = (await bare.CreateGroupAsync(
                ScimAccountDeletionValues.LeadScope,
                new ScimGroupCreate("IdP"),
                TestCancellationToken)).Id;

            var csvGroup = (await bare.CreateGroupAsync(
                ScimAccountDeletionValues.CsvScope,
                new ScimGroupCreate("CSV"),
                TestCancellationToken)).Id;

            var policy = new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                "idp",
                [
                    new ScimGroupRight("idp", idpGroup, "idp-a", "one"),
                    new ScimGroupRight("idp", idpGroup, "idp-b", "common"),
                    new ScimGroupRight("csv", csvGroup, "csv-a", "two", Tenant: "partner"),
                    new ScimGroupRight("csv", csvGroup, "csv-b", "common", Tenant: "partner"),
                ])
            {
                LinkedTenants = ["partner"],
                DeletionMarker = marker,
            };

            var leading = new LeadingSource(database, options, db, policy, idpGroup, csvGroup);
            var same = new ScimUserCreate("same", Active: true);
            leading.First = (await leading.Store.CreateUserAsync(
                ScimAccountDeletionValues.LeadScope,
                same,
                TestCancellationToken)).Id;

            leading.Second = (await leading.Store.CreateUserAsync(
                ScimAccountDeletionValues.CsvScope,
                same,
                TestCancellationToken)).Id;

            return leading;
        }

        /// <summary>Moves the account through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            LeadingStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal Task DeleteLeaderAsync() => Store.DeleteAsync(
            ScimAccountDeletionValues.LeadScope,
            ScimIdentityResourceTypes.User,
            First,
            null,
            TestCancellationToken);

        internal Task DeleteCsvAsync()
        {
            var (current, _) = ReadServices();

            return current.DeleteAsync(
                ScimAccountDeletionValues.CsvScope,
                ScimIdentityResourceTypes.User,
                Second,
                null,
                TestCancellationToken);
        }

        /// <summary>Gets the store and the administration on the reading context.</summary>
        internal (EfScimStore<AccountsDb> Store, ScimAccountAdministration<AccountsDb> Administration) ReadServices()
            => Services(_read, Policy, Host);

        internal Task<LocalAccount> ReadAccountAsync() => _read
            .Accounts
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        // WHY: The stages chain: the override needs both memberships, the final deletion needs the leader gone, and
        // the replacement needs both users deleted.
        private async Task EnterAsync(
            LeadingStage stage
        )
        {
            switch (stage)
            {
                case LeadingStage.LeadMembers:
                    await MembersAsync(Store, ScimAccountDeletionValues.LeadScope, IdpGroup, First);
                    break;
                case LeadingStage.CsvMembers:
                    await MembersAsync(Store, ScimAccountDeletionValues.CsvScope, CsvGroup, Second);
                    break;
                case LeadingStage.Overridden:
                    await OverrideAndLockAsync();
                    break;
                case LeadingStage.LeaderDeleted:
                    await DeleteLeaderAsync();
                    break;
                case LeadingStage.CsvDeleted:
                    await DeleteCsvAsync();
                    break;
                case LeadingStage.Replaced:
                    Host.AllowAutomaticBinding = false;
                    await using (var rebind = new AccountsDb(Options))
                    {
                        var (store, _) = Services(rebind, Policy, Host);
                        Replacement = (await store.CreateUserAsync(
                            ScimAccountDeletionValues.CsvScope,
                            new ScimUserCreate("same", Active: true),
                            TestCancellationToken)).Id;
                    }

                    break;
                case LeadingStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }

        /// <summary>Sets a local status override that deactivates the account and locks it for security.</summary>
        private async Task OverrideAndLockAsync()
        {
            var state = await Administration.InspectAsync(
                    ScimAccountDeletionValues.LeadScope,
                    "app",
                    First,
                    TestCancellationToken)
                ?? throw new InvalidOperationException("The leader has no link.");

            await Administration.SetStatusOverrideAsync(
                ScimAccountDeletionValues.LeadScope,
                "app",
                ScimAccountDeletionValues.OwnedAccount,
                true,
                state.TargetRevision ?? throw new InvalidOperationException("The link has no revision."),
                null,
                TestCancellationToken);

            var account = await Db.Accounts.SingleAsync(TestCancellationToken);
            account.SecurityLocked = true;
            await Db.SaveChangesAsync(TestCancellationToken);
        }
    }
}
