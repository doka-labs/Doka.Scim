using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    private static string Join(
        IEnumerable<string> values
    ) => string.Join(',', values.Order(StringComparer.Ordinal));

    private static string[] Split(
        string values
    ) => values.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>What the application sees of one account.</summary>
    private sealed record AccountView(
        bool Effective,
        string[] Rights,
        string LocalRights,
        string? Name,
        bool Marker
    );

    /// <summary>An account of the application with its local values beside the provider values.</summary>
    private sealed class AppAccount
    {
        public required string Key { get; init; }

        public bool Administrative { get; set; } = true;
        public bool Effective { get; set; } = true;
        public bool SecurityLocked { get; set; }
        public string ProviderRights { get; set; } = "";
        public string LocalRights { get; set; } = "local";
        public string? Name { get; set; }
        public string LocalName { get; init; } = "local-baseline";

        /// <summary>Gets or sets whether the application decided the name itself.</summary>
        public bool KeepsName { get; set; }

        public bool Marker { get; set; }
        public long? Revision { get; set; }

        internal AccountView View() => new(Effective, Split(ProviderRights), LocalRights, Name, Marker);

        internal void Apply(
            AccountEffect effect,
            ScimProfileProjection<AppAccount>? profile
        )
        {
            if (effect.Handover is { } handover)
            {
                Administrative = handover;
            }

            Effective = effect.Effective ?? Effective;
            Marker |= effect.Marker;
            ProviderRights = Join(
                Split(ProviderRights)
                    .Except(effect.Removed)
                    .Union(effect.Added));

            if (effect.Transfers)
            {
                LocalRights = Join(
                    Split(LocalRights)
                        .Union(effect.Removed));
            }

            foreach (var field in effect.Fields)
            {
                var projection = profile
                    ?? throw new InvalidOperationException("A profile effect needs the profile of the case.");

                projection.ApplyEffect(this, field, (row, _) => row.Name = row.LocalName);
            }
        }
    }

    /// <summary>One projected change in the shape both the host and the recipient of a delivery apply.</summary>
    private sealed record AccountEffect(
        bool? Effective,
        bool? Handover,
        bool Marker,
        IReadOnlyList<string> Added,
        IReadOnlyList<string> Removed,
        bool Transfers,
        IReadOnlyList<ScimProfileFieldEffect> Fields
    )
    {
        internal static AccountEffect From(
            ScimAccountProjection projection
        ) => new(
            projection.EffectiveActive,
            projection.HandoverStatus,
            projection.SignalDeletionMarker,
            projection.AddProviderRights,
            projection.RemoveProviderRights,
            false,
            projection.ProfileFields);

        internal static AccountEffect From(
            JsonElement payload
        ) => new(
            Flag(payload, "effectiveActive"),
            Flag(payload, "handoverStatus"),
            Flag(payload, "signalDeletionMarker") == true,
            ScimJsonValues.Required<string[]>(
                payload
                    .GetProperty("addProviderRights")
                    .GetRawText()),
            ScimJsonValues.Required<string[]>(
                payload
                    .GetProperty("removeProviderRights")
                    .GetRawText()),
            Flag(payload, "requestOwnershipTransfer") == true,
            payload.TryGetProperty("profileFields", out var fields)
                ? ScimJsonValues.Required<ScimProfileFieldEffect[]>(fields.GetRawText())
                : []);

        private static bool? Flag(
            JsonElement payload,
            string name
        )
        {
            var value = payload.GetProperty(name);

            return value.ValueKind == JsonValueKind.Null
                ? null
                : value.GetBoolean();
        }
    }

    /// <summary>A role of the application that a SCIM group manages.</summary>
    private sealed class AppRole
    {
        public required string Key { get; init; }
    }

    /// <summary>A member the application itself added to a role.</summary>
    private sealed class AppRoleMember
    {
        public int Id { get; init; }
        public required string RoleKey { get; init; }
    }

    /// <summary>Keeps one role per group and leaves the protection of local members to the foreign key.</summary>
    private sealed class RoleMapping : IScimResourceMapping<AppDb>
    {
        public async Task StageAsync(
            AppDb context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            if (change.Type != ScimIdentityResourceTypes.Group)
            {
                return;
            }

            var key = change.ResourceId;

            if (change.Before is null)
            {
                context.Roles.Add(new AppRole { Key = key });
            }
            else if (change.After is null)
            {
                context.Roles.Remove(
                    await context
                        .Roles
                        .AsTracking()
                        .SingleAsync(role => role.Key == key, cancellationToken));
            }
        }
    }

    private sealed class AppDb : DbContext
    {
        public AppDb(
            DbContextOptions<AppDb> options
        ) : base(options) { }

        public DbSet<AppAccount> Accounts => Set<AppAccount>();
        public DbSet<AppRole> Roles => Set<AppRole>();
        public DbSet<AppRoleMember> RoleMembers => Set<AppRoleMember>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<AppAccount>()
                .HasKey(row => row.Key);

            modelBuilder
                .Entity<AppRole>()
                .HasKey(row => row.Key);

            modelBuilder
                .Entity<AppRoleMember>()
                .HasOne<AppRole>()
                .WithMany()
                .HasForeignKey(row => row.RoleKey)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    /// <summary>The database of a recipient, with the receipts of the fenced target.</summary>
    private sealed class RecipientDb : DbContext
    {
        public RecipientDb(
            DbContextOptions<RecipientDb> options
        ) : base(options) { }

        public DbSet<AppAccount> Accounts => Set<AppAccount>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<AppAccount>()
                .HasKey(row => row.Key);

            modelBuilder.AddScimTargetReceipts("local_");
        }
    }

    private sealed class Host : IScimAccountHost<AppDb>, IScimAccountOwnershipHost<AppDb>
    {
        /// <summary>Gets or sets the account the next unlinked user resolves to.</summary>
        internal string? Next { get; set; }

        internal bool NewlyCreated { get; set; }
        internal IReadOnlySet<string>? Suppressed { get; set; }
        internal bool SuppressesAll { get; set; }

        /// <summary>Gets or sets whether the host refuses every effect of the reason.</summary>
        internal string? RefusedReason { get; set; }

        /// <summary>Gets or sets work that runs between the read of the account and its change.</summary>
        internal Func<Task>? BeforeApply { get; set; }

        internal ScimProfileProjection<AppAccount>? Profile { get; set; }
        internal List<ScimAccountProjection> Applied { get; } = [];
        internal ScimAccountProjection Last => Applied[^1];

        public Task<ScimAccountIdentity?> ResolveAsync(
            AppDb db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            Next is null
                ? null
                : AccountLine.Identity(Next));

        public async Task<ScimLocalAccount> ReadAsync(
            AppDb db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        )
        {
            var local = await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(row => row.Key == account.Key, cancellationToken);

            return new ScimLocalAccount(
                local.Administrative,
                local.SecurityLocked,
                NewlyCreated,
                Suppressed,
                SuppressesAll);
        }

        public Task AuthorizeAsync(
            AppDb db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => scope.ActorId == Hr.ActorId
            ? Task.CompletedTask
            : throw new UnauthorizedAccessException();

        public async Task ApplyAsync(
            AppDb db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            var local = await db
                .Accounts
                .AsTracking()
                .SingleAsync(row => row.Key == projection.Account.Key, cancellationToken);

            if (BeforeApply is { } hook)
            {
                await hook();
            }

            if (RefusedReason == projection.Cause)
            {
                throw new InvalidOperationException("The host refused the change.");
            }

            local.Apply(AccountEffect.From(projection), Profile);
            Applied.Add(projection);
        }

        public Task<bool> TryStageOwnedDeletionAsync(
            AppDb db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => Task.FromResult(false);

        public async Task TransferRightsAsync(
            AppDb db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            var local = await db
                .Accounts
                .AsTracking()
                .SingleAsync(row => row.Key == projection.Account.Key, cancellationToken);

            local.LocalRights = Join(
                Split(local.LocalRights)
                    .Union(projection.RemoveProviderRights));
        }
    }

    /// <summary>The effects a recipient applies to its own accounts, and the proof of each one.</summary>
    private sealed class RecipientEffects : IScimFencedTargetProjection<RecipientDb>
    {
        internal ScimProfileProjection<AppAccount>? Profile { get; set; }

        public Task<bool> IsAuthorizedAsync(
            RecipientDb context,
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(operation is { Tenant: "tenant", Target: "app", AccountProjection: true });

        public async Task ApplyAsync(
            RecipientDb context,
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            var key = ScimJsonValues.Required<string>(
                values
                    .GetProperty("account")
                    .GetRawText());

            var account = await context
                .Accounts
                .AsTracking()
                .SingleAsync(row => row.Key == key, cancellationToken);

            account.Apply(AccountEffect.From(values), Profile);
            account.Revision = operation.ResourceRevision;
        }

        public Task<ScimTargetEvidence?> VerifyAsync(
            RecipientDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => EvidenceAsync(context, operation, cancellationToken);

        public Task<bool> AuthorizeRepairAsync(
            RecipientDb context,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task RepairAsync(
            RecipientDb context,
            ScimRepairRequest request,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        ) => ApplyAllAsync(context, inputs, cancellationToken);

        public Task<ScimTargetEvidence?> VerifyRepairAsync(
            RecipientDb context,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => EvidenceAsync(context, request.Last, cancellationToken);

        public bool CanManage(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => administrator.ActorId == Hr.ActorId;

        private async Task ApplyAllAsync(
            RecipientDb context,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        )
        {
            foreach (var input in inputs)
            {
                await ApplyAsync(context, input.Operation, input.Values, cancellationToken);
            }
        }

        private static async Task<ScimTargetEvidence?> EvidenceAsync(
            RecipientDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        )
        {
            var accounts = await context
                .Accounts
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var account = accounts.Single(row => ScimIdentityReservation.KeyFor(
                    operation.Target,
                    row.Key,
                    AccountLine.Incarnation)
                == operation.ResourceId);

            return new ScimTargetEvidence(Guid.Parse(AccountLine.Incarnation), account.Revision, true);
        }
    }
}
