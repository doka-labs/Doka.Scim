using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAccountProjectionHostSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Builds a group input that replaces the members of the group with the given users or groups.</summary>
    private static ScimResourceInput GroupInput(
        string displayName,
        IEnumerable<string> members
    )
    {
        var type = ScimIdentityResourceTypes.Group;

        return ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    displayName,
                    members = members.Select(value => new { value }),
                }),
            type);
    }

    /// <summary>Creates the store schema and the single local account every case projects into.</summary>
    private static async Task SeedAccountAsync(
        DbContextOptions<AccountsDb> options
    )
    {
        await using var db = new AccountsDb(options);
        await db.Database.EnsureCreatedAsync(TestCancellationToken);
        db.Accounts.Add(new Account { LocalGrant = true });
        await db.SaveChangesAsync(TestCancellationToken);
    }

    private static async Task<Account> ReadAccountAsync(
        DbContextOptions<AccountsDb> options
    )
    {
        await using var db = new AccountsDb(options);

        return await db
            .Accounts
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);
    }

    /// <summary>Reads the groups the projected account rights originate from, in ordinal order.</summary>
    private static async Task<string[]> ReadOriginsAsync(
        DbContextOptions<AccountsDb> options
    )
    {
        await using var db = new AccountsDb(options);
        var origins = await db
            .Set<ScimAccountRight>()
            .Select(row => EF.Property<string>(row, "GroupId"))
            .ToListAsync(TestCancellationToken);

        return origins
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static async Task<int> CountEventsAsync(
        DbContextOptions<AccountsDb> options
    )
    {
        await using var db = new AccountsDb(options);

        return await db
            .Set<ScimAccountEvent>()
            .CountAsync(TestCancellationToken);
    }

    private protected sealed class Host : IScimAccountHost<AccountsDb>
    {
        private readonly ScimProfileProjection<Account> _fields;

        public Host(
            ScimProfileProjection<Account> fields
        )
        {
            _fields = fields;
        }

        public Action<ScimAccountProjection>? AfterApply { get; set; }
        public Func<CancellationToken, Task>? BeforeMembershipSave { get; set; }

        /// <summary>Gets or sets the step that runs after the host applied a projection that links a user.</summary>
        public Func<CancellationToken, Task>? BeforeLinkSave { get; set; }

        /// <summary>
        ///     Gets or sets whether every user resolves to an account of its own instead of the shared one.
        /// </summary>
        public bool AccountPerUser { get; init; }

        public Task<ScimAccountIdentity?> ResolveAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAccountIdentity?>(
            new ScimAccountIdentity(
                AccountPerUser
                    ? userId
                    : "account",
                "birth"));

        public Task<ScimLocalAccount> ReadAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => Task.FromResult(new ScimLocalAccount(true, false));

        public Task AuthorizeAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => scope is { TenantId: "tenant", SourceId: "owner", ActorId: "admin" }
            && target == "app"
            && operation is "inspect" or "profile-override" or "profile-override:Name"
                ? Task.CompletedTask
                : throw new UnauthorizedAccessException();

        public async Task ApplyAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            var account = await db.Accounts.SingleAsync(cancellationToken);
            foreach (var effect in projection.ProfileFields)
            {
                _fields.ApplyEffect(account, effect, (row, _) => row.Name = null);
            }

            if (projection.AddProviderRights.Contains("reader"))
            {
                account.ScimReader = true;
            }

            if (projection.RemoveProviderRights.Contains("reader"))
            {
                account.ScimReader = false;
            }

            if (projection.EffectiveActive.HasValue)
            {
                account.Effective = projection.EffectiveActive.Value;
            }

            AfterApply?.Invoke(projection);
            if (projection.Cause == "membership"
                && BeforeMembershipSave is { } wait)
            {
                await wait(cancellationToken);
            }

            if (projection.Cause == "link"
                && BeforeLinkSave is { } linking)
            {
                await linking(cancellationToken);
            }
        }
    }

    private protected sealed class Account
    {
        public string? Name { get; set; }
        public long Id { get; init; }
        public bool Effective { get; set; }
        public bool ScimReader { get; set; }
        public bool LocalGrant { get; init; }
    }

    private protected sealed class AccountsDb : DbContext
    {
        public AccountsDb(
            DbContextOptions<AccountsDb> options
        ) : base(options) { }

        public DbSet<Account> Accounts => Set<Account>();
    }
}
