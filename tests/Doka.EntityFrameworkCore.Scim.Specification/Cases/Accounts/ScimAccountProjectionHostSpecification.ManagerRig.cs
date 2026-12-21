using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    private enum ManagerStage
    {
        Created,
        RelatedA,
        RelatedB,
        AChanged,
        DeliveredA,
        DeliveredB,
        BChanged,
        Reconciled,
        DeliveredChanged,
        RelatedForeign,
        DeliveredForeign,
    }

    /// <summary>The name, the change count and the local role of the target account.</summary>

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record TargetView(
        string? Name,
        int Changes,
        string LocalRole
    );

    /// <summary>
    /// An employee whose manager display name is delivered to a separate target database; two managers live in the
    /// source of the employee and one in another source, and every delivery runs only when a case dispatches it.
    /// </summary>
    private sealed class Managers : IAsyncDisposable
    {
        private readonly ScimTestDatabase _source;
        private readonly ScimTestDatabase _target;
        private readonly ManagerTargetFactory _targetFactory;
        private ManagerCapture? _capture;
        private IServiceScope? _lifetime;
        private ServiceProvider? _provider;
        private ManagerStage _stage = ManagerStage.Created;
        private IScimDeliveryDispatcher? _worker;

        private Managers(
            ScimTestDatabase source,
            ScimTestDatabase target
        )
        {
            _source = source;
            _target = target;
            var sourceSettings = new DbContextOptionsBuilder<AccountsDb>();
            source.UseScim(sourceSettings);
            Db = new AccountsDb(sourceSettings.Options);
            var targetSettings = new DbContextOptionsBuilder<ManagerTarget>();
            target.UseHost(targetSettings);
            _targetFactory = new ManagerTargetFactory(targetSettings.Options);
            Bare = new EfScimStore<AccountsDb>(Db, new ScimUserNamePreparation(), TimeProvider.System, []);
        }

        internal ScimProvisioningScope Authorized { get; } =
            ScimAccountProjectionHostValues.Managers.East.WithManagerDisplayAccess((_, _, _) => Task.FromResult(true));

        internal AccountsDb Db { get; }

        private EfScimStore<AccountsDb> Bare { get; }

        internal ManagerRecipient Recipient { get; } = new();

        internal ManagerCapture Capture => _capture ?? throw new InvalidOperationException("The host has not started.");

        internal string A { get; private set; } = string.Empty;

        internal string B { get; private set; } = string.Empty;

        internal string Foreign { get; private set; } = string.Empty;

        internal string Employee { get; private set; } = string.Empty;

        internal EfScimStore<AccountsDb> Store => Lifetime.GetRequiredService<EfScimStore<AccountsDb>>();

        internal IScimDeliveryDispatcher Worker
            => _worker ?? throw new InvalidOperationException("The host has not started.");

        private IServiceProvider Lifetime
            => (_lifetime ?? throw new InvalidOperationException("The host has not started.")).ServiceProvider;

        public async ValueTask DisposeAsync()
        {
            _lifetime?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }

            await Db.DisposeAsync();
            await _target.DisposeAsync();
            await _source.DisposeAsync();
        }

        internal static async Task<Managers> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var source = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var target = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var managers = new Managers(source, target);
            await using (var setup = managers._targetFactory.CreateDbContext())
            {
                await setup.Database.EnsureCreatedAsync(TestCancellationToken);
                setup.Accounts.Add(
                    new ManagerAccount
                    {
                        Id = "account",
                        LocalRole = "local",
                    });

                await setup.SaveChangesAsync(TestCancellationToken);
            }

            await managers.Db.Database.EnsureCreatedAsync(TestCancellationToken);
            managers.A = await managers.CreateUserAsync(
                ScimAccountProjectionHostValues.Managers.East,
                "lead-a",
                "Original A");

            managers.B = await managers.CreateUserAsync(
                ScimAccountProjectionHostValues.Managers.East,
                "lead-b",
                "Original B");

            managers.Foreign = await managers.CreateUserAsync(
                ScimAccountProjectionHostValues.Managers.West,
                "lead-other",
                "Other source");

            managers.Employee = await managers.CreateUserAsync(
                ScimAccountProjectionHostValues.Managers.East,
                "employee",
                null);

            managers.BuildHost();

            return managers;
        }

        /// <summary>Moves the relationships through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            ManagerStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        /// <summary>Points the manager reference of the employee at the given user.</summary>
        internal Task<ScimResourceSnapshot> RelateAsync(
            string manager
        )
        {
            var user = ScimIdentityResourceTypes.User;
            var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
            var body = new Dictionary<string, object>
            {
                ["schemas"] = new[] { user.BaseSchema.Id, enterprise },
                ["userName"] = "employee",
                [enterprise] = new
                {
                    manager = new Dictionary<string, string>
                    {
                        ["$ref"] = new Uri(ScimAccountProjectionHostValues.Managers.Root, "Users/" + manager)
                            .AbsoluteUri,
                    },
                },
            };

            return Store.ReplaceAsync(
                Authorized,
                user,
                Employee,
                ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), user),
                null,
                TestCancellationToken);
        }

        /// <summary>Changes the display name of a manager outside the projection host.</summary>
        internal Task<ScimResourceSnapshot> RenameAsync(
            string id,
            string userName,
            string displayName
        )
        {
            var user = ScimIdentityResourceTypes.User;

            return Bare.ReplaceAsync(
                ScimAccountProjectionHostValues.Managers.East,
                user,
                id,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { user.BaseSchema.Id },
                            userName,
                            displayName,
                        }),
                    user),
                null,
                TestCancellationToken);
        }

        internal async Task ReconcileAsync()
        {
            var administration = Lifetime.GetRequiredService<ScimAccountAdministration<AccountsDb>>();
            var link = await administration.InspectAsync(Authorized, "app", Employee, TestCancellationToken)
                ?? throw new InvalidOperationException("The employee has no account link.");

            await administration.ReconcileAsync(
                Authorized,
                "app",
                new ScimAccountIdentity("account", "birth"),
                link.TargetRevision ?? throw new InvalidOperationException("The account link has no revision."),
                TestCancellationToken);
        }

        internal async Task<TargetView> ObserveAsync()
        {
            await using var reader = _targetFactory.CreateDbContext();
            var account = await reader
                .Accounts
                .AsNoTracking()
                .SingleAsync(TestCancellationToken);

            return new TargetView(account.Name, account.Changes, account.LocalRole);
        }

        private async Task<string> CreateUserAsync(
            ScimProvisioningScope scope,
            string userName,
            string? displayName
        ) => (await Bare.CreateUserAsync(
            scope,
            new ScimUserCreate(userName, DisplayName: displayName),
            TestCancellationToken)).Id;

        private void BuildHost()
        {
            var map = new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "reports-to", "v1")
                .Text(ScimIdentitySchemas.EnterpriseUser.Id + ":manager.displayName", row => row.Name)
                .Compile();

            var capture = new ManagerCapture(Employee, A, B);
            var receiver = new EfScimFencedTarget<ManagerTarget>(_targetFactory, Recipient);
            _capture = capture;
            _provider = new ServiceCollection()
                .AddSingleton(Db)
                .AddSingleton<IScimUserNamePreparation>(new ScimUserNamePreparation())
                .AddSingleton(TimeProvider.System)
                .AddSingleton(capture)
                .AddSingleton(receiver)
                .AddScoped<EfScimStore<AccountsDb>>()
                .AddSingleton<IScimProfileManagerAccess>(capture)
                .AddSingleton<IScimResourceMapping<AccountsDb>>(capture)
                .AddSingleton<ScimJournalPolicy>(capture)
                .AddScimDurableAccountProjection<AccountsDb, ManagerCapture, EfScimFencedTarget<ManagerTarget>>(
                    new ScimAccountPolicy("tenant", "app", 1, null, []) { LinkedTenants = ["partner"] },
                    "account-admin")
                .AddScimManagedProfile<AccountsDb, Account>(
                    new ScimManagedProfile<Account>("tenant", "app", 1, map, [new ScimProfileOwner("Name", ["owner"])]))
                .BuildServiceProvider();

            _lifetime = _provider.CreateScope();
            _worker = _lifetime
                .ServiceProvider
                .GetRequiredService<IScimDeliveryRegistration>()
                .Resolve(_lifetime.ServiceProvider);
        }

        private async Task DispatchAsync()
        {
            var progress = await Worker.DispatchAsync(TestCancellationToken);
            if (progress != ScimDeliveryProgress.Confirmed)
            {
                throw new InvalidOperationException("The delivery was not confirmed.");
            }
        }

        // WHY: Each delivery takes the oldest committed relationship, so the relationships and renames have to be
        // committed and dispatched in this order for the target to see each manager name once.
        private Task EnterAsync(
            ManagerStage stage
        ) => stage switch
        {
            ManagerStage.RelatedA => RelateAsync(A),
            ManagerStage.RelatedB => RelateAsync(B),
            ManagerStage.AChanged => RenameAsync(A, "lead-a", "Changed A"),
            ManagerStage.DeliveredA
                or ManagerStage.DeliveredB
                or ManagerStage.DeliveredChanged
                or ManagerStage.DeliveredForeign => DispatchAsync(),
            ManagerStage.BChanged => RenameAsync(B, "lead-b", "Changed B"),
            ManagerStage.Reconciled => ReconcileAsync(),
            ManagerStage.RelatedForeign => RelateAsync(Foreign),
            _ => throw new InvalidOperationException("The stage has no transition."),
        };
    }
}
