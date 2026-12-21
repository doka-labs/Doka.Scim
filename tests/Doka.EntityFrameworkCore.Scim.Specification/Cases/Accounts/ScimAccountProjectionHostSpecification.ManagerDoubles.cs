using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    private sealed class ManagerCapture : ScimJournalPolicy, IScimProfileManagerAccess,
        IScimResourceMapping<AccountsDb>, IScimAccountBinding<AccountsDb>
    {
        private readonly string _a;
        private readonly string _b;
        private readonly string _employee;

        public ManagerCapture(
            string employee,
            string a,
            string b
        )
        {
            _employee = employee;
            _a = a;
            _b = b;
        }

        internal List<string> Released { get; } = [];
        internal List<JsonElement> SourceImages { get; } = [];

        public Task<ScimAccountIdentity?> ResolveAsync(
            AccountsDb db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            scope is { TenantId: "tenant", SourceId: "owner" } && target == "app" && userId == _employee
                ? new ScimAccountIdentity("account", "birth")
                : null);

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
            && operation is "inspect" or "reconcile"
                ? Task.CompletedTask
                : throw new UnauthorizedAccessException();

        public Task<bool> CanReadAsync(
            ScimProvisioningScope actor,
            ScimProfileManagerRecipient recipient,
            string sourceId,
            string employeeId,
            ScimResourceTypeDefinition managerType,
            string managerId,
            CancellationToken cancellationToken
        )
        {
            var allowed = actor is { TenantId: "tenant", SourceId: "owner", ActorId: "admin" }
                && sourceId == "owner"
                && employeeId == _employee
                && recipient is
                {
                    MappingId: "reports-to",
                    MappingGeneration: "v1",
                    Target: "app",
                    TargetGeneration: 1,
                    Account: { Key: "account", Incarnation: "birth" },
                }
                && managerType.Name == "User"
                && (managerId == _a || managerId == _b);

            if (allowed)
            {
                Released.Add(managerId);
            }

            return Task.FromResult(allowed);
        }

        public Task StageAsync(
            AccountsDb context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            if (before is not null)
            {
                SourceImages.Add(before.Resource.Clone());
            }

            if (after is not null)
            {
                SourceImages.Add(after.Resource.Clone());
            }

            return Task.CompletedTask;
        }

        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => true;
    }

    private sealed class ManagerTargetFactory : IDbContextFactory<ManagerTarget>
    {
        private readonly DbContextOptions<ManagerTarget> _options;

        public ManagerTargetFactory(
            DbContextOptions<ManagerTarget> options
        )
        {
            _options = options;
        }

        public ManagerTarget CreateDbContext() => new(_options);
    }

    private sealed class ManagerTarget : DbContext
    {
        public ManagerTarget(
            DbContextOptions<ManagerTarget> options
        ) : base(options) { }

        internal DbSet<ManagerAccount> Accounts => Set<ManagerAccount>();

        protected override void OnModelCreating(
            ModelBuilder builder
        )
        {
            builder
                .Entity<ManagerAccount>()
                .HasKey(row => row.Id);

            builder.AddScimTargetReceipts();
        }
    }

    private sealed class ManagerAccount
    {
        public required string Id { get; init; }
        public string? Name { get; set; }
        public required string LocalRole { get; init; }
        public int Changes { get; set; }
        public long Revision { get; set; }
    }

    private sealed class ManagerRecipient : IScimFencedTargetProjection<ManagerTarget>
    {
        private readonly Guid _incarnation = Guid.NewGuid();

        internal List<AppliedManager> Applied { get; } = [];

        public Task<bool> IsAuthorizedAsync(
            ManagerTarget context,
            ScimTargetOperation op,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            op.AccountProjection
            && op is { Tenant: "tenant", Source: "account-admin", Target: "app", Mapping: "account-projection" });

        public async Task ApplyAsync(
            ManagerTarget context,
            ScimTargetOperation op,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            var row = await context.Accounts.SingleAsync(account => account.Id == "account", cancellationToken);
            var fields = values
                    .GetProperty("profileFields")
                    .Deserialize<ScimProfileFieldEffect[]>()
                ?? throw new InvalidOperationException("The delivery has no profile fields.");

            var field = fields.Single();
            Applied.Add(
                new AppliedManager(
                    values
                        .GetProperty("account")
                        .GetString(),
                    values
                        .GetProperty("incarnation")
                        .GetString(),
                    field.Destination,
                    field.Origins.Count));

            row.Name = field.Effective?.GetString();
            row.Revision = op.ResourceRevision ?? throw new InvalidOperationException("Missing account revision.");
            row.Changes++;
        }

        public async Task<ScimTargetEvidence?> VerifyAsync(
            ManagerTarget db,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        )
        {
            var row = await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(cancellationToken);

            return new ScimTargetEvidence(_incarnation, row.Revision, true);
        }

        public bool CanManage(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => false;

        public Task<bool> AuthorizeRepairAsync(
            ManagerTarget db,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult(false);

        public Task RepairAsync(
            ManagerTarget db,
            ScimRepairRequest request,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task<ScimTargetEvidence?> VerifyRepairAsync(
            ManagerTarget db,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimTargetEvidence?>(null);
    }

    /// <summary>The account, incarnation, destination and origin count of one applied manager delivery.</summary>

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record AppliedManager(
        string? AccountId,
        string? Incarnation,
        string Destination,
        int Origins
    );
}
