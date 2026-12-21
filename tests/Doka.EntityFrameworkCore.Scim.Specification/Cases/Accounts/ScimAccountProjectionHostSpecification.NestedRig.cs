using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    private enum NestedStage
    {
        Created,
        Rejected,
        Quarantined,
        Retried,
        SiblingLinked,
        ChildDeleted,
        DirectAdded,
        DirectRemoved,
    }

    /// <summary>
    /// A parent group whose mapped reader right reaches 129 users only through a nested child group, so the grant
    /// spans two staging batches.
    /// </summary>
    private sealed class Nested : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly AccountsDb _db;
        private readonly AccountsDb _retryContext;
        private NestedStage _stage = NestedStage.Created;

        private Nested(
            ScimTestDatabase database,
            DbContextOptions<AccountsDb> options,
            AccountsDb db,
            string parent,
            string child
        )
        {
            _database = database;
            Options = options;
            _db = db;
            _retryContext = new AccountsDb(options);
            Parent = parent;
            Child = child;
            Host = new Host(
                new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v1")
                    .Text("displayName", account => account.Name)
                    .Compile()) { AccountPerUser = true };

            var mapping = new ScimAccountMapping<AccountsDb>(
                new ScimAccountPolicy(
                    "tenant",
                    "app",
                    1,
                    null,
                    [new ScimGroupRight("owner", parent, "parent-grant", "reader", true)])
                {
                    LinkedTenants = ["partner"],
                },
                Host,
                TimeProvider.System);

            Store = new EfScimStore<AccountsDb>(
                db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                [mapping],
                [mapping]);

            Retry = new EfScimStore<AccountsDb>(
                _retryContext,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                [mapping],
                [mapping]);
        }

        internal DbContextOptions<AccountsDb> Options { get; }

        internal Host Host { get; }

        /// <summary>Gets the store of the first host context, which a host rejection quarantines.</summary>
        internal EfScimStore<AccountsDb> Store { get; }

        /// <summary>Gets the store of a second host context for the retry and every later write.</summary>
        internal EfScimStore<AccountsDb> Retry { get; }

        internal string Parent { get; }

        internal string Child { get; }

        internal string Sibling { get; private set; } = string.Empty;

        internal List<string> Users { get; } = [];

        internal int Journal { get; private set; }

        internal int Events { get; private set; }

        internal long OriginalRevision { get; private set; }

        internal string OriginalResource { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await _retryContext.DisposeAsync();
            await _db.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<Nested> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var builder = new DbContextOptionsBuilder<AccountsDb>();
            database.UseScim(builder, "Ac_");
            await SeedAccountAsync(builder.Options);
            var db = new AccountsDb(builder.Options);
            var bare = new EfScimStore<AccountsDb>(db, new ScimUserNamePreparation(), TimeProvider.System, []);
            var parent = (await bare.CreateGroupAsync(
                ScimAccountProjectionHostValues.Nested.Scope,
                new ScimGroupCreate("parent"),
                TestCancellationToken)).Id;

            var child = (await bare.CreateGroupAsync(
                ScimAccountProjectionHostValues.Nested.Scope,
                new ScimGroupCreate("child"),
                TestCancellationToken)).Id;

            var nested = new Nested(database, builder.Options, db, parent, child);
            for (var i = 0; i < 129; i++)
            {
                var user = await nested.Store.CreateUserAsync(
                    ScimAccountProjectionHostValues.Nested.Scope,
                    new ScimUserCreate($"member-{i}"),
                    TestCancellationToken);

                nested.Users.Add(user.Id);
            }

            await SetMembersAsync(nested.Store, child, "child", nested.Users);
            nested.Journal = await db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken);

            nested.Events = await db
                .Set<ScimAccountEvent>()
                .CountAsync(TestCancellationToken);

            var original = await nested.ReadParentAsync(db);
            nested.OriginalRevision = original.Revision;
            nested.OriginalResource = original.Resource.GetRawText();

            return nested;
        }

        /// <summary>Moves the groups through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            NestedStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal Task<ScimResourceSnapshot> SetParentAsync(
            EfScimStore<AccountsDb> writer,
            IEnumerable<string> members
        ) => SetMembersAsync(writer, Parent, "parent", members);

        /// <summary>Gets the parent members with or without the first user as a direct member.</summary>
        internal string[] ParentMembers(
            bool direct
        ) => direct
            ? [Sibling, Users[0]]
            : [Sibling];

        internal async Task<ScimResourceSnapshot> ReadParentAsync(
            AccountsDb db
        )
        {
            var read = new EfScimStore<AccountsDb>(db, new ScimUserNamePreparation(), TimeProvider.System, []);

            return await read.GetAsync(
                    ScimAccountProjectionHostValues.Nested.Scope,
                    ScimIdentityResourceTypes.Group,
                    Parent,
                    TestCancellationToken)
                ?? throw new InvalidOperationException("The parent group does not exist.");
        }

        internal async Task<NestedRight[]> ReadRightsAsync()
        {
            await using var db = new AccountsDb(Options);

            return await db
                .Set<ScimAccountRight>()
                .Join(
                    db.Set<ScimAccountLink>(),
                    right => right.LinkId,
                    link => link.Id,
                    (right, link) => new NestedRight(link.UserId, right.GroupId, right.Direct))
                .ToArrayAsync(TestCancellationToken);
        }

        internal async Task<long> MaxTargetRevisionAsync()
        {
            await using var db = new AccountsDb(Options);

            return await db
                .Set<ScimAccountEvent>()
                .MaxAsync(row => row.TargetRevision, TestCancellationToken);
        }

        private static Task<ScimResourceSnapshot> SetMembersAsync(
            EfScimStore<AccountsDb> writer,
            string id,
            string name,
            IEnumerable<string> members
        ) => writer.ReplaceAsync(
            ScimAccountProjectionHostValues.Nested.Scope,
            ScimIdentityResourceTypes.Group,
            id,
            GroupInput(name, members),
            null,
            TestCancellationToken);

        // WHY: The first context stays quarantined after the host rejection, so every stage after it writes through
        // the retry context, and the origins of the first user build on the sibling the earlier stages linked.
        private async Task EnterAsync(
            NestedStage stage
        )
        {
            switch (stage)
            {
                case NestedStage.Rejected:
                    Host.AfterApply = _ => throw new InvalidOperationException(HostRejection);
                    _ = await Record.ExceptionAsync(() => SetParentAsync(Store, [Child]));
                    break;
                case NestedStage.Quarantined:
                    _ = await Record.ExceptionAsync(() => SetParentAsync(Store, [Child]));
                    break;
                case NestedStage.Retried:
                    Host.AfterApply = null;
                    await SetParentAsync(Retry, [Child]);
                    break;
                case NestedStage.SiblingLinked:
                    var sibling = await Retry.CreateGroupAsync(
                        ScimAccountProjectionHostValues.Nested.Scope,
                        new ScimGroupCreate("sibling"),
                        TestCancellationToken);

                    Sibling = sibling.Id;

                    await SetMembersAsync(Retry, Sibling, "sibling", Users);
                    await SetParentAsync(Retry, [Child, Sibling]);
                    break;
                case NestedStage.ChildDeleted:
                    await Retry.DeleteAsync(
                        ScimAccountProjectionHostValues.Nested.Scope,
                        ScimIdentityResourceTypes.Group,
                        Child,
                        null,
                        TestCancellationToken);

                    break;
                case NestedStage.DirectAdded:
                    await SetParentAsync(Retry, ParentMembers(true));
                    break;
                case NestedStage.DirectRemoved:
                    await SetParentAsync(Retry, ParentMembers(false));
                    break;
                case NestedStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }

    /// <summary>
    /// One projected right: the user it reaches, the group it originates from, and whether it is direct.
    /// </summary>
    private sealed record NestedRight(
        string UserId,
        string GroupId,
        bool Direct
    );
}
