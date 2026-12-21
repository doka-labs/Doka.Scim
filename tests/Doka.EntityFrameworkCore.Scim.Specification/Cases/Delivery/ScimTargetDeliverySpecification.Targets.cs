using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    private static ScimDeliveryProfile CreateAccountProfile() => new(
        "tenant",
        "idp",
        "app",
        "account",
        1,
        ScimIdentityResourceTypes.User,
        [new ScimFilterPath(null, "active", null)]);

    private static Task<ScimDeliveryMessage> ReadSingleMessageAsync(
        TestDb db,
        CancellationToken cancellationToken
    ) => db
        .Set<ScimDeliveryMessage>()
        .AsNoTracking()
        .SingleAsync(cancellationToken);

    /// <summary>
    /// The source database and the recipient database of one case, with the store context of the source.
    /// </summary>
    private sealed class RecoveryRig : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ScimTestDatabase _recipientDatabase;

        private RecoveryRig(
            ScimTestDatabase database,
            ScimTestDatabase recipientDatabase,
            QueryTrackingBehavior tracking
        )
        {
            _database = database;
            _recipientDatabase = recipientDatabase;
            Sandbox = new Sandbox(database);
            Db = Sandbox.Open();
            Db.ChangeTracker.QueryTrackingBehavior = tracking;
            Targets = new TargetFactory(recipientDatabase, tracking);
        }

        internal Sandbox Sandbox { get; }

        internal TestDb Db { get; }

        internal TargetFactory Targets { get; }

        internal ScimTestDatabase Database => _database;

        public async ValueTask DisposeAsync()
        {
            Targets.Dispose();
            await Db.DisposeAsync();
            Sandbox.Dispose();
            await _recipientDatabase.DisposeAsync();
            await _database.DisposeAsync();
        }

        /// <summary>Creates a dispatcher of the account-free profile on the context, as one case worker.</summary>
        internal EfScimDeliveryDispatcher<TestDb> Dispatcher(
            TestDb db,
            ScimDeliveryOptions options
        )
        {
            var profile = CreateProfile();

            return new EfScimDeliveryDispatcher<TestDb>(
                Sandbox.Store(db, profile),
                profile,
                new EfScimFencedTarget<TargetDb>(Targets, new TargetProjection()),
                Sandbox.Clock,
                options);
        }

        internal static async Task<RecoveryRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken,
            QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
            try
            {
                var recipientDatabase = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
                return new RecoveryRig(database, recipientDatabase, tracking);
            }
            catch
            {
                await database.DisposeAsync();
                throw;
            }
        }

        internal async Task<int> CountAccountsAsync(
            CancellationToken cancellationToken
        )
        {
            await using var target = Targets.CreateDbContext();
            return await target.Accounts.CountAsync(cancellationToken);
        }

        internal async Task<TargetAccount> ReadAccountAsync(
            CancellationToken cancellationToken
        )
        {
            await using var target = Targets.CreateDbContext();

            return await target
                .Accounts
                .AsNoTracking()
                .SingleAsync(cancellationToken);
        }

        internal async Task<long> ReadFenceSequenceAsync(
            CancellationToken cancellationToken
        )
        {
            await using var target = Targets.CreateDbContext();

            return (await target
                .Set<ScimTargetFenceRow>()
                .AsNoTracking()
                .SingleAsync(cancellationToken)).Sequence;
        }
    }

    private sealed class Notices : IScimIncidentSink
    {
        internal List<ScimIncidentNotice> Items { get; } = [];
        internal bool Accept { get; init; } = true;

        public Task<bool> NotifyAsync(
            ScimIncidentNotice notice,
            CancellationToken cancellationToken
        )
        {
            Items.Add(notice);
            return Task.FromResult(Accept);
        }
    }

    private sealed class ResumeDecision
    {
        public required string Id { get; init; }
        public long Revision { get; set; }
    }

    private sealed class ResumeSource : IScimResumeProjectionSource<TestDb>
    {
        public Task<bool> CanManageAsync(
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        ) => Task.FromResult(scope.ActorId == Scope.ActorId && target.Decision == "status");

        public async Task<ScimResumeAnalysis> InspectAsync(
            TestDb db,
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        )
        {
            var state = await db
                .Decisions
                .AsNoTracking()
                .SingleAsync(row => row.Id == target.ObjectKey, cancellationToken);

            return new ScimResumeAnalysis(
                state.Revision,
                1,
                target.Incarnation,
                "v1",
                ["admin"],
                [],
                ["account"],
                ["active"],
                true);
        }

        public async Task<ScimResumeProjection> StageAsync(
            TestDb db,
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            ScimResumeAnalysis current,
            CancellationToken cancellationToken
        )
        {
            var state = await db.Decisions.SingleAsync(row => row.Id == target.ObjectKey, cancellationToken);
            state.Revision++;

            return new ScimResumeProjection(
                state.Revision,
                1,
                JsonSerializer.SerializeToElement(new { active = true }));
        }
    }

    private sealed class TargetFactory : IDbContextFactory<TargetDb>, IDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;

        private readonly Action<DbContextOptionsBuilder<TargetDb>> _extend;
        private readonly QueryTrackingBehavior _tracking;

        internal TargetFactory(
            ScimTestDatabase database,
            QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll
        ) : this(database, tracking, _ => { }) { }

        /// <summary>Creates target contexts whose options a test extends, for example with interceptors.</summary>
        internal TargetFactory(
            ScimTestDatabase database,
            QueryTrackingBehavior tracking,
            Action<DbContextOptionsBuilder<TargetDb>> extend
        )
        {
            _database = database;
            _tracking = tracking;
            _extend = extend;
            _connection = database.CreateScimConnection();
            _connection.Open();
            using var db = CreateDbContext();
            db.Database.EnsureCreated();
        }

        public TargetDb CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<TargetDb>();
            _database.UseHost(builder, _connection);
            _extend(builder);

            return new TargetDb(
                builder.UseQueryTrackingBehavior(_tracking)
                    .Options);
        }

        public void Dispose() => _connection.Dispose();
    }

    private sealed class TargetDb : DbContext
    {
        public TargetDb(
            DbContextOptions<TargetDb> options
        ) : base(options) { }

        public DbSet<TargetAccount> Accounts => Set<TargetAccount>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder.AddScimTargetReceipts("local_");
    }

    private sealed class TargetAccount
    {
        public required string Id { get; init; }
        public string? PreferredEmail { get; set; }
        public string Note { get; init; } = "local-only";
        public bool EffectiveActive { get; set; }
        public long? Revision { get; set; }
        public string? Marker { get; set; }
    }

    private sealed class TargetProjection : IScimFencedTargetProjection<TargetDb>
    {
        internal Guid Incarnation { get; } = Guid.NewGuid();
        internal bool RefuseOrdinary { get; set; }
        internal string? DeniedField { get; set; }
        internal Func<TargetDb, ScimTargetOperation, CancellationToken, Task<bool>>? CheckFirstEffect { get; init; }
        internal ScimProfileProjection<TargetAccount>? Profile { get; init; }

        public Task<bool> CanApplyAsync(
            TargetDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => CheckFirstEffect?.Invoke(context, operation, cancellationToken) ?? Task.FromResult(true);

        public Task<bool> IsAuthorizedAsync(
            TargetDb context,
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            operation is { Tenant: "tenant", Source: "idp", Target: "app" }
            && fields.All(field => field != DeniedField));

        public Task<bool> AuthorizeRepairAsync(
            TargetDb context,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult(request.PolicyRevision == "1");

        public bool CanManage(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => administrator.ActorId == Scope.ActorId;

        public bool CanManageResumption(
            ScimProvisioningScope administrator,
            ScimResumeTarget target,
            string mapping,
            string resourceType
        ) => administrator.ActorId == Scope.ActorId
            && administrator.TenantId == Scope.TenantId
            && administrator.SourceId == Scope.SourceId
            && target is { Area: "accounts", Target: "app", Decision: "status" }
            && mapping == "account"
            && resourceType == "User";

        public async Task ApplyAsync(
            TargetDb context,
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            var account = await context
                .Accounts
                .AsTracking()
                .SingleOrDefaultAsync(item => item.Id == operation.ResourceId, cancellationToken);

            if (account is null)
            {
                account = new TargetAccount { Id = operation.ResourceId };
                context.Add(account);
            }

            account.EffectiveActive = values.TryGetProperty(ScimIdentitySchemas.User.Id + ":active", out var value)
                && value.ValueKind == JsonValueKind.True;

            account.Revision = operation.ResourceRevision;
            if (values.TryGetProperty(ScimIdentitySchemas.User.Id + ":emails.value", out var addresses))
            {
                var preferred = values.GetProperty(ScimIdentitySchemas.User.Id + ":emails.primary");
                var index = Enumerable
                    .Range(0, addresses.GetArrayLength())
                    .Single(i => preferred[i].ValueKind == JsonValueKind.True);

                account.PreferredEmail = addresses[index]
                    .GetString();
            }

            if (Profile is null)
            {
                account.Marker = operation.Management is null
                    ? null
                    : JsonSerializer.Serialize(operation.Management);
            }

            if (values.TryGetProperty("profileFields", out var fields))
            {
                foreach (var effect in Assert.IsType<ScimProfileFieldEffect[]>(
                    fields.Deserialize<ScimProfileFieldEffect[]>(),
                    exactMatch: false))
                {
                    Assert
                        .IsType<ScimProfileProjection<TargetAccount>>(Profile, exactMatch: false)
                        .ApplyEffect(account, effect, (row, _) => row.Marker = row.Note);
                }
            }
        }

        public async Task<ScimTargetEvidence?> VerifyAsync(
            TargetDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => RefuseOrdinary
            ? null
            : await EvidenceAsync(context, operation, cancellationToken);

        public async Task RepairAsync(
            TargetDb context,
            ScimRepairRequest request,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        )
        {
            if (request.Requested == ScimRepairMethod.Redeliver)
            {
                await ApplyAsync(context, request.Last, inputs[^1].Values, cancellationToken);
            }
            else if (request.Requested == ScimRepairMethod.Reconcile)
            {
                // WHY: Reconciliation must not see a payload; a double that received one cannot reproduce the case.
                if (inputs.Any(input => input.Values.ValueKind != JsonValueKind.Undefined))
                {
                    throw new InvalidOperationException("Reconciliation received a payload.");
                }

                var currentAuthorizedProjection = JsonSerializer.SerializeToElement(
                    new Dictionary<string, bool> { [ScimIdentitySchemas.User.Id + ":active"] = false });

                await ApplyAsync(context, request.Last, currentAuthorizedProjection, cancellationToken);
            }
        }

        public Task<ScimTargetEvidence?> VerifyRepairAsync(
            TargetDb context,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => EvidenceAsync(context, request.Last, cancellationToken);

        private async Task<ScimTargetEvidence?> EvidenceAsync(
            TargetDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        )
        {
            var row = await context
                .Accounts
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == operation.ResourceId, cancellationToken);

            return new ScimTargetEvidence(
                Incarnation,
                row?.Revision,
                row is not null,
                Profile is null && row?.Marker is { } marker
                    ? JsonSerializer.Deserialize<ScimTargetResumeMarker>(marker)
                    : null);
        }
    }
}
