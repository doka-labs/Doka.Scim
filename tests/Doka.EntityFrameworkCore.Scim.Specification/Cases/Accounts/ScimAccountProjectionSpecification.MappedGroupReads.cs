using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(4, 1)]
    [DatabaseLines(129, 2)]
    public async Task ReplaceAsync_MappedGroupMembersAdded_GrantsTheReaderRightPerAccountWithBatchedReads(
        int databaseLevel,
        int efLevel,
        int memberCount,
        int batches
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = Create(database, connection, observer);
        var staff = await MappedStaff.ArrangeAsync(database, db, observer, memberCount);

        // Act
        var additions = await staff.ChangeAsync(staff.Members);

        // Assert
        Assert.Equal(
            memberCount,
            await db
                .Set<ScimAccountRight>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(memberCount, staff.AccountHost.Effects.Count);
        Assert.True(staff.Subjects.SetEquals(staff.AccountHost.Effects.Select(projection => projection.Account.Key)));
        Assert.All(
            staff.AccountHost.Effects,
            projection =>
            {
                Assert.Equal("reader", Assert.Single(projection.AddProviderRights));
                Assert.Empty(projection.RemoveProviderRights);
            });

        TestContext.Current.TestOutputHelper?.WriteLine(
            FormattableString.Invariant($"Reads (account, links, rights): adding {additions}, batches {batches}."));

        Assert.InRange(additions.Accounts, 0, batches);
        Assert.InRange(additions.Links, 0, batches * 2);
        Assert.InRange(additions.Rights, 0, batches * 2);
    }

    [Theory]
    [DatabaseLines(4, 1)]
    [DatabaseLines(129, 2)]
    public async Task ReplaceAsync_MappedGroupMembersWithdrawn_RevokesEveryReaderRightWithBatchedReads(
        int databaseLevel,
        int efLevel,
        int memberCount,
        int batches
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = Create(database, connection, observer);
        var staff = await MappedStaff.ArrangeAsync(database, db, observer, memberCount);
        await staff.ChangeAsync(staff.Members);
        RequireOutcome(
            memberCount,
            await db
                .Set<ScimAccountRight>()
                .CountAsync(TestCancellationToken));

        // Act
        var withdrawals = await staff.ChangeAsync([]);

        // Assert
        Assert.Empty(
            await db
                .Set<ScimAccountRight>()
                .ToListAsync(TestCancellationToken));

        Assert.Equal(memberCount, staff.AccountHost.Effects.Count);
        Assert.True(staff.Subjects.SetEquals(staff.AccountHost.Effects.Select(projection => projection.Account.Key)));
        Assert.All(
            staff.AccountHost.Effects,
            projection =>
            {
                Assert.Equal("reader", Assert.Single(projection.RemoveProviderRights));
                Assert.Empty(projection.AddProviderRights);
            });

        TestContext.Current.TestOutputHelper?.WriteLine(
            FormattableString.Invariant(
                $"Reads (account, links, rights): withdrawing {withdrawals}, batches {batches}."));

        Assert.InRange(withdrawals.Accounts, 0, batches);
        Assert.InRange(withdrawals.Links, 0, batches * 2);
        Assert.InRange(withdrawals.Rights, 0, batches * 2);
    }

    /// <summary>A group whose membership grants a reader right, with one distinct account per member user.</summary>
    private sealed class MappedStaff
    {
        private readonly ScimTestDatabase _database;
        private readonly Db _db;
        private readonly string _group;
        private readonly ScimQueryObserver _observer;
        private readonly EfScimStore<Db> _store;

        private MappedStaff(
            ScimTestDatabase database,
            Db db,
            ScimQueryObserver observer,
            EfScimStore<Db> store,
            string group,
            DistinctAccountHost host
        )
        {
            _database = database;
            _db = db;
            _observer = observer;
            _store = store;
            _group = group;
            AccountHost = host;
        }

        internal DistinctAccountHost AccountHost { get; }

        internal JsonArray Members { get; } = [];

        internal HashSet<string> Subjects { get; } = new(StringComparer.Ordinal);

        internal static async Task<MappedStaff> ArrangeAsync(
            ScimTestDatabase database,
            Db db,
            ScimQueryObserver observer,
            int memberCount
        )
        {
            var group = (await CreateStore(db)
                .CreateGroupAsync(Hr, new ScimGroupCreate("staff"), TestCancellationToken)).Id;

            var host = new DistinctAccountHost();
            var mapping = new ScimAccountMapping<Db>(
                new ScimAccountPolicy(
                    "tenant",
                    "app",
                    1,
                    null,
                    [new ScimGroupRight("hr", group, "staff-map", "reader")]) { LinkedTenants = ["partner"] },
                host,
                TimeProvider.System);

            var staff = new MappedStaff(database, db, observer, CreateStore(db, mapping), group, host);
            for (var i = 0; i < memberCount; i++)
            {
                var id = (await staff._store.CreateUserAsync(
                    Hr,
                    new ScimUserCreate(FormattableString.Invariant($"member-{i}")),
                    TestCancellationToken)).Id;

                staff.Subjects.Add(id);
                staff.Members.Add(new JsonObject { ["value"] = id });
            }

            return staff;
        }

        /// <summary>Replaces the group membership and counts the account, link and right reads it caused.</summary>
        internal async Task<(int Accounts, int Links, int Rights)> ChangeAsync(
            JsonArray membership
        )
        {
            _db.ChangeTracker.Clear();
            _observer.Reads.Clear();
            AccountHost.Effects.Clear();
            await Replace(
                _store,
                Hr,
                ScimIdentityResourceTypes.Group,
                _group,
                new JsonObject
                {
                    ["displayName"] = "staff",
                    ["members"] = membership.DeepClone(),
                });

            return (Reads("ScimAccounts"), Reads("ScimAccountLinks"), Reads("ScimAccountRights"));
        }

        private int Reads(
            string table
        ) => _observer.Reads.Count(sql => sql.StartsWith("SELECT", StringComparison.Ordinal)
            && sql.Contains("FROM " + _database.QuoteIdentifier("Ac_" + table), StringComparison.Ordinal));
    }

    private sealed class DistinctAccountHost : IScimAccountHost<Db>
    {
        internal List<ScimAccountProjection> Effects { get; } = [];

        public Task<ScimAccountIdentity?> ResolveAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAccountIdentity?>(new ScimAccountIdentity(userId, "first"));

        public Task<ScimLocalAccount> ReadAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => Task.FromResult(new ScimLocalAccount(true, false));

        public Task AuthorizeAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task ApplyAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            Effects.Add(projection);
            return Task.CompletedTask;
        }
    }
}
