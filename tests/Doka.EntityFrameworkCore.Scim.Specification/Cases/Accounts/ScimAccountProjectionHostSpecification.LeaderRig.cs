using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    private enum LeaderStage
    {
        Created,
        LeaderCreated,
        MembersSet,
        StatusChanged,
        OverrideSet,
        AuthoritativeReplaced,
        OverrideCleared,
    }

    /// <summary>
    /// One local account projected from a leading source and a CSV source; each source maps its own reader group,
    /// and the leading source keeps the display name of the account when it removes it.
    /// </summary>
    private sealed class Leader : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly AccountsDb _db;
        private IServiceScope? _access;
        private ServiceProvider? _provider;
        private LeaderStage _stage = LeaderStage.Created;

        private Leader(
            ScimTestDatabase database,
            DbContextOptions<AccountsDb> options
        )
        {
            _database = database;
            Options = options;
            _db = new AccountsDb(options);
        }

        internal DbContextOptions<AccountsDb> Options { get; }

        internal string OwnerReaders { get; private set; } = string.Empty;

        internal string CsvReaders { get; private set; } = string.Empty;

        internal string Unrelated { get; private set; } = string.Empty;

        internal string FirstId { get; private set; } = string.Empty;

        internal string SecondId { get; private set; } = string.Empty;

        internal long AuthoritativeRevision { get; private set; }

        internal EfScimStore<AccountsDb> Store => Service<EfScimStore<AccountsDb>>();

        public async ValueTask DisposeAsync()
        {
            _access?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }

            await _db.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<Leader> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var settings = new DbContextOptionsBuilder<AccountsDb>();
            database.UseScim(settings, "Ac_");
            var leader = new Leader(database, settings.Options);
            await SeedAccountAsync(leader.Options);
            var setup = new EfScimStore<AccountsDb>(leader._db, new ScimUserNamePreparation(), TimeProvider.System, []);
            leader.OwnerReaders = await CreateGroupAsync(setup, ScimAccountProjectionHostValues.Leader.Lead, "Readers");
            leader.CsvReaders = await CreateGroupAsync(setup, ScimAccountProjectionHostValues.Leader.Csv, "Readers");
            leader.Unrelated = await CreateGroupAsync(
                setup,
                ScimAccountProjectionHostValues.Leader.Lead,
                "Local directory group");

            leader.BuildProvider();

            return leader;
        }

        /// <summary>Moves the account through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            LeaderStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal async Task CreateSecondAsync() => SecondId = (await Store.CreateUserAsync(
            ScimAccountProjectionHostValues.Leader.Csv,
            new ScimUserCreate("one", DisplayName: "other display", Active: true),
            TestCancellationToken)).Id;

        internal Task<ScimResourceSnapshot> SetMembersAsync(
            ScimProvisioningScope scope,
            string group,
            string userId
        ) => Store.ReplaceAsync(
            scope,
            ScimIdentityResourceTypes.Group,
            group,
            GroupInput("Readers", [userId]),
            null,
            TestCancellationToken);

        /// <summary>
        /// Replaces one user with the status of the given step: the leader deactivates, the CSV source deactivates,
        /// the CSV source omits the status, the leader reactivates, and the CSV source reactivates.
        /// </summary>
        internal Task ChangeStatusAsync(
            int step
        ) => step switch
        {
            1 => ReplaceStatusAsync(ScimAccountProjectionHostValues.Leader.Lead, FirstId, false),
            2 => ReplaceStatusAsync(ScimAccountProjectionHostValues.Leader.Csv, SecondId, false),
            3 => ReplaceStatusAsync(ScimAccountProjectionHostValues.Leader.Csv, SecondId, null),
            4 => ReplaceStatusAsync(ScimAccountProjectionHostValues.Leader.Lead, FirstId, true),
            5 => ReplaceStatusAsync(ScimAccountProjectionHostValues.Leader.Csv, SecondId, true),
            _ => throw new InvalidOperationException("The status change has no step " + step + "."),
        };

        internal async Task SetOverrideAsync(
            ScimLocalOverride<JsonElement> value
        )
        {
            var admin = Service<ScimAccountAdministration<AccountsDb>>();
            var inspection =
                await admin.InspectAsync(
                    ScimAccountProjectionHostValues.Leader.Lead,
                    "app",
                    FirstId,
                    TestCancellationToken)
                ?? throw new InvalidOperationException("The account has no projection.");

            await admin.SetProfileOverrideAsync(
                ScimAccountProjectionHostValues.Leader.Lead,
                "app",
                new ScimAccountIdentity("account", "birth"),
                "Name",
                value,
                inspection.TargetRevision ?? throw new InvalidOperationException("The account has no revision."),
                TestCancellationToken);
        }

        internal Task<ScimResourceSnapshot> ReplaceWithoutDisplayNameAsync() => Store.ReplaceAsync(
            ScimAccountProjectionHostValues.Leader.Lead,
            ScimIdentityResourceTypes.User,
            FirstId,
            ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"one","active":true}
                    """u8.ToArray(),
                ScimIdentityResourceTypes.User),
            null,
            TestCancellationToken);

        private static async Task<string> CreateGroupAsync(
            EfScimStore<AccountsDb> store,
            ScimProvisioningScope scope,
            string name
        ) => (await store.CreateGroupAsync(scope, new ScimGroupCreate(name), TestCancellationToken)).Id;

        private T Service<T>()
            where T : notnull => (_access ?? throw new InvalidOperationException("The host has not started."))
            .ServiceProvider.GetRequiredService<T>();

        private void BuildProvider()
        {
            var fields = new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v1")
                .Text("displayName", account => account.Name, keepOnRemoval: true)
                .Compile();

            _provider = new ServiceCollection()
                .AddSingleton(_db)
                .AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>()
                .AddSingleton(TimeProvider.System)
                .AddSingleton(new Host(fields))
                .AddScoped<EfScimStore<AccountsDb>>()
                .AddScimAccountProjection<AccountsDb, Host>(
                    new ScimAccountPolicy(
                        "tenant",
                        "app",
                        1,
                        "owner",
                        [
                            new ScimGroupRight("owner", OwnerReaders, "owner-read", "reader"),
                            new ScimGroupRight("csv", CsvReaders, "csv-read", "reader", Tenant: "partner"),
                        ]) { LinkedTenants = ["partner"] })
                .AddScimManagedProfile<AccountsDb, Account>(
                    new ScimManagedProfile<Account>(
                        "tenant",
                        "app",
                        1,
                        fields,
                        [new ScimProfileOwner("Name", ["owner"])]))
                .BuildServiceProvider();

            _access = _provider.CreateScope();
        }

        private async Task ReplaceStatusAsync(
            ScimProvisioningScope scope,
            string id,
            bool? active
        )
        {
            var type = ScimIdentityResourceTypes.User;
            var user = new Dictionary<string, object>
            {
                ["schemas"] = new[] { type.BaseSchema.Id },
                ["userName"] = "one",
                ["displayName"] = scope.SourceId == ScimAccountProjectionHostValues.Leader.Lead.SourceId
                    ? "owner display"
                    : "other display",
            };

            if (active is { } value)
            {
                user["active"] = value;
            }

            await Store.ReplaceAsync(
                scope,
                type,
                id,
                ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(user), type),
                null,
                TestCancellationToken);
        }

        // WHY: The stages chain: the members need both users, the override needs the account revision the status
        // changes left, and clearing the override needs the authoritative replacement before it.
        private async Task EnterAsync(
            LeaderStage stage
        )
        {
            switch (stage)
            {
                case LeaderStage.LeaderCreated:
                    FirstId = (await Store.CreateUserAsync(
                        ScimAccountProjectionHostValues.Leader.Lead,
                        new ScimUserCreate("one", DisplayName: "owner display", Active: true),
                        TestCancellationToken)).Id;

                    break;
                case LeaderStage.MembersSet:
                    await CreateSecondAsync();
                    await SetMembersAsync(ScimAccountProjectionHostValues.Leader.Lead, OwnerReaders, FirstId);
                    await SetMembersAsync(ScimAccountProjectionHostValues.Leader.Csv, CsvReaders, SecondId);
                    break;
                case LeaderStage.StatusChanged:
                    for (var step = 1; step <= 5; step++)
                    {
                        await ChangeStatusAsync(step);
                    }

                    break;
                case LeaderStage.OverrideSet:
                    await SetMembersAsync(ScimAccountProjectionHostValues.Leader.Lead, Unrelated, FirstId);
                    await SetOverrideAsync(
                        new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("manual")));

                    break;
                case LeaderStage.AuthoritativeReplaced:
                    AuthoritativeRevision = (await ReplaceWithoutDisplayNameAsync()).Revision;
                    break;
                case LeaderStage.OverrideCleared:
                    await SetOverrideAsync(default);
                    break;
                case LeaderStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }
}
