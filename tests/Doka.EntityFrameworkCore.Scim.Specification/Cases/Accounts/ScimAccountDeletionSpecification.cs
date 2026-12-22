using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountDeletionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAccountDeletionSpecification(
        TServer server
    ) : base(server) { }

    private protected static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private protected static DbContextOptions<AccountsDb> CreateOptions(
        ScimTestDatabase database
    )
    {
        var builder = new DbContextOptionsBuilder<AccountsDb>();
        database.UseHost(builder);

        return builder.UseScimStore("Lifecycle_")
            .Options;
    }

    private protected static async Task InitializeAsync(
        AccountsDb db,
        bool localGrant
    )
    {
        await db.Database.EnsureCreatedAsync(TestCancellationToken);
        db.Accounts.Add(
            new LocalAccount
            {
                Id = 1,
                LocalGrant = localGrant,
                ProviderOwned = true,
            });

        await db.SaveChangesAsync(TestCancellationToken);
    }

    private protected static (EfScimStore<AccountsDb>, ScimAccountAdministration<AccountsDb>) Services(
        AccountsDb db,
        ScimAccountPolicy policy,
        AccountHost host
    )
    {
        var mapping = new ScimAccountMapping<AccountsDb>(policy, host, TimeProvider.System);
        var store = new EfScimStore<AccountsDb>(
            db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            [mapping],
            [mapping]);

        return (store, new ScimAccountAdministration<AccountsDb>(store, [mapping]));
    }

    private static async Task MembersAsync(
        EfScimStore<AccountsDb> store,
        ScimProvisioningScope scope,
        string group,
        string user
    )
    {
        var type = ScimIdentityResourceTypes.Group;
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                displayName = "group",
                members = new[] { new { value = user } },
            });

        await store.ReplaceAsync(
            scope,
            type,
            group,
            ScimResourceInputValidator.Parse(body, type),
            null,
            TestCancellationToken);
    }

    private static Task<string[]> RightsAsync(
        AccountsDb db
    ) => db
        .ProviderGrants
        .OrderBy(row => row.Right)
        .Select(row => row.Right)
        .ToArrayAsync(TestCancellationToken);

    private protected sealed class AccountHost : IScimAccountHost<AccountsDb>, IScimAccountOwnershipHost<AccountsDb>
    {
        internal bool AllowAutomaticBinding { get; set; } = true;
        internal Func<CancellationToken, Task>? BeforeProof { get; set; }

        /// <summary>Leaves the dependency check to the restricting foreign key of the database.</summary>
        internal bool TrustsForeignKey { get; init; }

        /// <summary>Stages a row that the database refuses for a reason other than the deleted account.</summary>
        internal bool StagesRowWithoutAccount { get; init; }

        internal int OwnershipAttempts { get; private set; }
        internal ScimAccountProjection? LastDeletion { get; private set; }

        public Task<ScimAccountIdentity?> ResolveAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            AllowAutomaticBinding
                ? ScimAccountDeletionValues.OwnedAccount
                : null);

        public async Task<ScimLocalAccount> ReadAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        )
        {
            var current = await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(cancellationToken);

            return new ScimLocalAccount(current.Effective, current.SecurityLocked);
        }

        public Task AuthorizeAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        )
        {
            if (scope.ActorId != "admin")
            {
                throw new UnauthorizedAccessException();
            }

            return Task.CompletedTask;
        }

        public async Task ApplyAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            if (projection.DeletionOrigin is not null)
            {
                LastDeletion = projection;
            }

            var account = await db.Accounts.SingleAsync(cancellationToken);
            foreach (var right in projection.RemoveProviderRights)
            {
                db.ProviderGrants.Remove(
                    await db.ProviderGrants.SingleAsync(row => row.Right == right, cancellationToken));
            }

            foreach (var right in projection.AddProviderRights)
            {
                db.ProviderGrants.Add(new ProviderGrant { Right = right });
            }

            if (projection.EffectiveActive.HasValue)
            {
                account.Effective = projection.EffectiveActive.Value;
            }

            if (projection.SignalDeletionMarker
                && account.DeletedAtTicks is null)
            {
                account.DeletedAtTicks = projection.Changed.UtcTicks;
                account.MarkerOperation = projection.OperationId;
            }
        }

        public async Task<bool> TryStageOwnedDeletionAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            OwnershipAttempts++;
            if (db.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException("The ownership proof ran outside the deletion transaction.");
            }

            if (BeforeProof is not null)
            {
                await BeforeProof(cancellationToken);
            }

            var current = await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(cancellationToken);

            if (projection.Account != ScimAccountDeletionValues.OwnedAccount
                || projection.RemainingLinks != 0
                || !current.ProviderOwned
                || current.LocalGrant
                || (!TrustsForeignKey
                    && await db.Dependencies.AnyAsync(row => row.AccountId == current.Id, cancellationToken)))
            {
                return false;
            }

            if (StagesRowWithoutAccount)
            {
                db.Dependencies.Add(new LocalDependency { AccountId = current.Id + 1 });
            }

            db.Accounts.Remove(
                await db.Accounts.FindAsync([current.Id], cancellationToken) ?? throw new InvalidOperationException());

            return true;
        }

        public Task TransferRightsOnDetachAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();
    }

    private protected sealed class AccountsDb : DbContext
    {
        public AccountsDb(
            DbContextOptions<AccountsDb> options
        ) : base(options) { }

        public DbSet<LocalAccount> Accounts => Set<LocalAccount>();
        public DbSet<ProviderGrant> ProviderGrants => Set<ProviderGrant>();
        public DbSet<LocalDependency> Dependencies => Set<LocalDependency>();

        protected override void OnModelCreating(
            ModelBuilder builder
        )
        {
            // WHY: The cases give the account its key, and SQL Server rejects an explicit value for an identity
            // column; the key is therefore not generated on any engine.
            builder
                .Entity<LocalAccount>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            builder
                .Entity<LocalDependency>()
                .HasOne<LocalAccount>()
                .WithMany()
                .HasForeignKey(row => row.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    private protected sealed class LocalAccount
    {
        public long Id { get; init; }
        public bool ProviderOwned { get; set; }
        public bool LocalGrant { get; set; }
        public bool Effective { get; set; }
        public bool SecurityLocked { get; set; }
        public long? DeletedAtTicks { get; set; }
        public string? MarkerOperation { get; set; }
    }

    private protected sealed class ProviderGrant
    {
        public int Id { get; init; }
        public required string Right { get; init; }
    }

    private protected sealed class LocalDependency
    {
        public long Id { get; init; }
        public long AccountId { get; init; }
    }
}
