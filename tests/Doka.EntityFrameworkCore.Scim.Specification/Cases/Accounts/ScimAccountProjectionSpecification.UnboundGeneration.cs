using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PendingGenerationAsync_UsersNeverLinked_FindsNoLinkedAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);

        // Act
        var pending = await unbound.Admin.PendingGenerationAsync(Hr, "app", 1, TestCancellationToken);

        // Assert
        Assert.Empty(pending);
    }

    [Theory]
    [DatabaseLines("hr", 1, "user")]
    [DatabaseLines("csv", 2, "other")]
    public async Task PendingUnboundGenerationAsync_UsersOfEachSource_ListsTheUserOfThatSource(
        int databaseLevel,
        int efLevel,
        string source,
        int pageSize,
        string expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        var scope = new ScimProvisioningScope(
            source == "csv"
                ? "partner"
                : "tenant",
            source,
            "admin");

        // Act
        var pending = await unbound.Admin.PendingUnboundGenerationAsync(scope, "app", pageSize, TestCancellationToken);

        // Assert
        Assert.Equal(
            unbound.UserOf(expected),
            Assert.Single(pending)
                .UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingUnboundGenerationAsync_ActorWithoutTheRight_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        var nobody = new ScimProvisioningScope("tenant", "hr", "nobody");

        // Act
        var error = await Record.ExceptionAsync(()
            => unbound.Admin.PendingUnboundGenerationAsync(nobody, "app", 1, TestCancellationToken));

        // Assert
        Assert.IsType<UnauthorizedAccessException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_CandidateOfAnotherSource_Returns404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        var candidate = await unbound.CandidateAsync();

        // Act
        var error = await Record.ExceptionAsync(()
            => unbound.Admin.ReconcileUnboundAsync(Csv, candidate, TestCancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_CandidateOfAnotherGeneration_Returns412(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        var candidate = await unbound.CandidateAsync();

        // Act
        var error = await Record.ExceptionAsync(() => unbound.Admin.ReconcileUnboundAsync(
            Hr,
            candidate with { ProposedGeneration = 3 },
            TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_SubjectChangedSinceTheCandidate_Returns412(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        var candidate = await unbound.CandidateAsync();
        await SetStatus(unbound.Initial, Hr, unbound.User, true);

        // Act
        var error = await Record.ExceptionAsync(()
            => unbound.Admin.ReconcileUnboundAsync(Hr, candidate, TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_CurrentCandidate_LinksTheAccountFromTheCurrentMembership(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        var candidate = await unbound.ActiveCandidateAsync();

        // Act
        await unbound.Admin.ReconcileUnboundAsync(Hr, candidate, TestCancellationToken);

        // Assert
        var link = await unbound.Admin.InspectAsync(Hr, "app", unbound.User, TestCancellationToken);
        Assert.NotNull(link);
        Assert.Equal(Account, link.Account);
        Assert.Equal(["new"], await ProviderRights(nextDb));
        Assert.True(
            (await nextDb
                .Accounts
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_CandidateReplayedFromAnotherContext_Returns412AndLeavesNothingPending(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        var candidate = await unbound.ActiveCandidateAsync();
        await unbound.Admin.ReconcileUnboundAsync(Hr, candidate, TestCancellationToken);
        await using var retry = Create(database, connection);
        var replay = new ScimAccountAdministration<Db>(CreateStore(retry, unbound.Policy), [unbound.Policy]);

        // Act
        var error = await Record.ExceptionAsync(() => replay.ReconcileUnboundAsync(
            Hr,
            candidate,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Empty(await unbound.Admin.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SetStatus_ThroughTheEarlierGenerationAfterTheRebuild_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        await unbound.Admin.ReconcileUnboundAsync(Hr, await unbound.ActiveCandidateAsync(), TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => SetStatus(unbound.Initial, Hr, unbound.User, false));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetStatus_ThroughTheCurrentGenerationAfterTheRebuild_RemovesTheGroupRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        await unbound.Admin.ReconcileUnboundAsync(Hr, await unbound.ActiveCandidateAsync(), TestCancellationToken);

        // Act
        await SetStatus(unbound.Store, Hr, unbound.User, false);

        // Assert
        Assert.Empty(await ProviderRights(nextDb));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_UserAfterTheRebuild_MarksItsLinkDeleted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var firstDb = Create(database, connection);
        await using var nextDb = Create(database, connection);
        var unbound = await UnboundGeneration.ArrangeAsync(firstDb, nextDb);
        await unbound.Admin.ReconcileUnboundAsync(Hr, await unbound.ActiveCandidateAsync(), TestCancellationToken);
        await SetStatus(unbound.Store, Hr, unbound.User, false);

        // Act
        await unbound.Store.DeleteAsync(Hr, ScimIdentityResourceTypes.User, unbound.User, null, TestCancellationToken);

        // Assert
        var link = await unbound.Admin.InspectAsync(Hr, "app", unbound.User, TestCancellationToken);
        Assert.NotNull(link);
        Assert.True(link.Deleted);
    }

    /// <summary>
    /// Users of two sources written under a first generation without a resolvable account, one of them in a group,
    /// and the second generation that maps that group.
    /// </summary>
    private sealed class UnboundGeneration
    {
        private readonly Dictionary<string, string> _users;

        private UnboundGeneration(
            Host host,
            EfScimStore<Db> initial,
            ScimAccountMapping<Db> policy,
            EfScimStore<Db> store,
            string user,
            string other
        )
        {
            Host = host;
            Initial = initial;
            Policy = policy;
            Store = store;
            User = user;
            Admin = new ScimAccountAdministration<Db>(store, [policy]);
            _users = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["user"] = user,
                ["other"] = other,
            };
        }

        private Host Host { get; }

        internal EfScimStore<Db> Initial { get; }

        internal ScimAccountMapping<Db> Policy { get; }

        internal EfScimStore<Db> Store { get; }

        internal ScimAccountAdministration<Db> Admin { get; }

        internal string User { get; }

        internal string UserOf(
            string role
        ) => _users[role];

        internal static async Task<UnboundGeneration> ArrangeAsync(
            Db firstDb,
            Db nextDb
        )
        {
            var host = new Host();
            var original = new ScimAccountMapping<Db>(
                new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
                host,
                TimeProvider.System);

            var initial = CreateStore(firstDb, original);
            var user = (await initial.CreateUserAsync(
                Hr,
                new ScimUserCreate("source", Active: false),
                TestCancellationToken)).Id;

            var other = (await initial.CreateUserAsync(Csv, new ScimUserCreate("other"), TestCancellationToken)).Id;
            var group = (await initial.CreateGroupAsync(Hr, new ScimGroupCreate("eligible"), TestCancellationToken)).Id;
            await SetMembers(initial, Hr, group, "eligible", user);
            var policy = new ScimAccountMapping<Db>(
                new ScimAccountPolicy("tenant", "app", 2, "hr", [new ScimGroupRight("hr", group, "rule", "new")])
                {
                    LinkedTenants = ["partner"],
                },
                host,
                TimeProvider.System);

            return new UnboundGeneration(host, initial, policy, CreateStore(nextDb, policy), user, other);
        }

        internal async Task<ScimUnboundAccountTransition> CandidateAsync()
            => (await Admin.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken)).Single();

        /// <summary>
        /// Activates the user through the earlier generation and returns the candidate of that state.
        /// </summary>
        internal async Task<ScimUnboundAccountTransition> ActiveCandidateAsync()
        {
            await SetStatus(Initial, Hr, User, true);
            var candidate = await CandidateAsync();
            Host.Automatic = true;

            return candidate;
        }
    }
}
