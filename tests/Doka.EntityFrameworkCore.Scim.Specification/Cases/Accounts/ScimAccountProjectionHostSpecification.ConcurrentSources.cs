using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_ConcurrentMembershipChangesOfTwoSources_CommitAtLeastOne(
        int databaseLevel,
        int efLevel,
        bool add
    )
    {
        // Arrange
        await using var sources = await TwoSources.StartAsync(Server, databaseLevel, efLevel);
        await sources.ArrangeBeforeAsync(add);

        // Act
        var writes = await sources.RaceAsync(add);

        // Assert
        Assert.Contains(writes, write => write.Committed);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_ConcurrentMembershipChangesOfTwoSources_ReportEachOutcomeAsTransactionEvidence(
        int databaseLevel,
        int efLevel,
        bool add
    )
    {
        // Arrange
        await using var sources = await TwoSources.StartAsync(Server, databaseLevel, efLevel);
        await sources.ArrangeBeforeAsync(add);

        // Act
        var writes = await sources.RaceAsync(add);

        // Assert
        Assert.All(
            writes,
            write => Assert.Contains(
                write.Outcome,
                new ScimTransactionOutcome?[] { ScimTransactionOutcome.Committed, ScimTransactionOutcome.RolledBack }));

        Assert.Equal(
            writes.Select(write => write.Committed),
            writes.Select(write => write.Outcome == ScimTransactionOutcome.Committed));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_ConcurrentMembershipChangesOfTwoSources_ProjectExactlyTheCommittedChanges(
        int databaseLevel,
        int efLevel,
        bool add
    )
    {
        // Arrange
        await using var sources = await TwoSources.StartAsync(Server, databaseLevel, efLevel);
        await sources.ArrangeBeforeAsync(add);
        var events = await CountEventsAsync(sources.Options);

        // Act
        var writes = await sources.RaceAsync(add);

        // Assert
        var origins = await ReadOriginsAsync(sources.Options);
        Assert.Equal(
            writes
                .Where(write => write.Committed == add)
                .Select(write => write.Group)
                .Order(StringComparer.Ordinal),
            origins);

        Assert.Equal(events + writes.Count(write => write.Committed), await CountEventsAsync(sources.Options));
        var account = await ReadAccountAsync(sources.Options);
        Assert.Equal((origins.Length > 0, true), (account.ScimReader, account.LocalGrant));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RetryOfTheRolledBackSourceAfterAddingRace_GrantsBothSourcesReaderRights(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var sources = await TwoSources.StartAsync(Server, databaseLevel, efLevel);
        var events = await CountEventsAsync(sources.Options);
        var writes = await sources.RaceAsync(true);

        // Act
        var retries = await sources.RetryRolledBackAsync(writes, true);

        // Assert
        Assert.All(retries, retry => Assert.True(retry.Committed));
        Assert.Equal(
            new[] { sources.HrGroup, sources.CsvGroup }.Order(StringComparer.Ordinal),
            await ReadOriginsAsync(sources.Options));

        var account = await ReadAccountAsync(sources.Options);
        Assert.Equal((true, true), (account.ScimReader, account.LocalGrant));
        Assert.Equal(events + 2, await CountEventsAsync(sources.Options));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RetryOfTheRolledBackSourceAfterRemovingRace_RemovesEveryReaderRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var sources = await TwoSources.StartAsync(Server, databaseLevel, efLevel);
        await sources.ArrangeBeforeAsync(false);
        var events = await CountEventsAsync(sources.Options);
        var writes = await sources.RaceAsync(false);

        // Act
        var retries = await sources.RetryRolledBackAsync(writes, false);

        // Assert
        Assert.All(retries, retry => Assert.True(retry.Committed));
        Assert.Empty(await ReadOriginsAsync(sources.Options));
        var account = await ReadAccountAsync(sources.Options);
        Assert.Equal((false, true), (account.ScimReader, account.LocalGrant));
        Assert.Equal(events + 2, await CountEventsAsync(sources.Options));
    }

    /// <summary>
    /// One local account projected from two sources whose staff groups each map a reader right; both sources change
    /// the membership of their user at the same moment.
    /// </summary>
    private sealed class TwoSources : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ScimAccountMapping<AccountsDb> _mapping;

        private TwoSources(
            ScimTestDatabase database,
            DbContextOptions<AccountsDb> options,
            string hrGroup,
            string csvGroup
        )
        {
            _database = database;
            Options = options;
            HrGroup = hrGroup;
            CsvGroup = csvGroup;
            var host = new Host(
                new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v1")
                    .Text("displayName", account => account.Name)
                    .Compile());

            _mapping = new ScimAccountMapping<AccountsDb>(
                new ScimAccountPolicy(
                    "tenant",
                    "app",
                    1,
                    null,
                    [
                        new ScimGroupRight("owner", hrGroup, "hr-read", "reader"),
                        new ScimGroupRight("csv", csvGroup, "csv-read", "reader", Tenant: "partner"),
                    ]) { LinkedTenants = ["partner"] },
                host,
                TimeProvider.System);
        }

        internal DbContextOptions<AccountsDb> Options { get; }

        internal string HrGroup { get; }

        internal string CsvGroup { get; }

        private string HrUser { get; set; } = string.Empty;

        private string CsvUser { get; set; } = string.Empty;

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        internal static async Task<TwoSources> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var builder = new DbContextOptionsBuilder<AccountsDb>();
            database.UseScim(builder, "Ac_");
            await SeedAccountAsync(builder.Options);
            await using var seed = new AccountsDb(builder.Options);
            var bare = new EfScimStore<AccountsDb>(seed, new ScimUserNamePreparation(), TimeProvider.System, []);
            var hrGroup = (await bare.CreateGroupAsync(
                ScimAccountProjectionHostValues.TwoSources.Hr,
                new ScimGroupCreate("staff"),
                TestCancellationToken)).Id;

            var csvGroup = (await bare.CreateGroupAsync(
                ScimAccountProjectionHostValues.TwoSources.Csv,
                new ScimGroupCreate("staff"),
                TestCancellationToken)).Id;

            var sources = new TwoSources(database, builder.Options, hrGroup, csvGroup);
            var setup = sources.Store(seed);
            var person = new ScimUserCreate("person");
            sources.HrUser = (await setup.CreateUserAsync(
                ScimAccountProjectionHostValues.TwoSources.Hr,
                person,
                TestCancellationToken)).Id;

            sources.CsvUser = (await setup.CreateUserAsync(
                ScimAccountProjectionHostValues.TwoSources.Csv,
                person,
                TestCancellationToken)).Id;

            return sources;
        }

        /// <summary>Grants both readers first when the case removes them; adding cases start without members.</summary>
        internal async Task ArrangeBeforeAsync(
            bool add
        )
        {
            if (add)
            {
                return;
            }

            var writes = await RaceAsync(true);
            var retries = await RetryRolledBackAsync(writes, true);
            if (retries.Any(retry => !retry.Committed))
            {
                throw new InvalidOperationException("The adding retry did not commit.");
            }
        }

        /// <summary>Starts the membership change of both sources together and waits for both outcomes.</summary>
        internal async Task<SourceWrite[]> RaceAsync(
            bool add
        )
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var left = WriteAsync(ScimAccountProjectionHostValues.TwoSources.Hr, HrGroup, HrUser, add, start.Task);
            var right = WriteAsync(ScimAccountProjectionHostValues.TwoSources.Csv, CsvGroup, CsvUser, add, start.Task);
            start.SetResult();

            return await Task.WhenAll(left, right);
        }

        /// <summary>Repeats the change of every source whose racing write rolled back.</summary>
        internal async Task<SourceWrite[]> RetryRolledBackAsync(
            SourceWrite[] writes,
            bool add
        )
        {
            List<SourceWrite> retries = [];
            foreach (var write in writes.Where(write => !write.Committed))
            {
                var user = write.Group == HrGroup
                    ? HrUser
                    : CsvUser;

                retries.Add(await WriteAsync(write.Scope, write.Group, user, add, Task.CompletedTask));
            }

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            return retries.ToArray();
        }

        private EfScimStore<AccountsDb> Store(
            AccountsDb db
        ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, [], [_mapping], [_mapping]);

        /// <summary>
        /// Replaces the members of one staff group in a context of its own; a 503 is the expected loser of the race
        /// and reports a rolled back transaction.
        /// </summary>
        private async Task<SourceWrite> WriteAsync(
            ScimProvisioningScope scope,
            string group,
            string user,
            bool add,
            Task start
        )
        {
            await using var db = new AccountsDb(Options);
            string[] members = add
                ? [user]
                : [];

            var outcome = new ScimTransactionEvidence();
            await start.WaitAsync(TestCancellationToken);
            try
            {
                await Store(db)
                    .ReplaceAsync(
                        scope.WithTransactionEvidence(outcome),
                        ScimIdentityResourceTypes.Group,
                        group,
                        GroupInput("staff", members),
                        null,
                        TestCancellationToken);

                return new SourceWrite(scope, group, true, outcome.Outcome);
            }
            catch (ScimProtocolException error) when (error.Status == 503)
            {
                return new SourceWrite(scope, group, false, outcome.Outcome);
            }
        }
    }

    /// <summary>The outcome of one membership write and the transaction evidence it reported.</summary>
    private sealed record SourceWrite(
        ScimProvisioningScope Scope,
        string Group,
        bool Committed,
        ScimTransactionOutcome? Outcome
    );
}
