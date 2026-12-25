namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimTargetDeliverySpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Scope => ScimTargetDeliveryValues.Scope;
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimDeliveryProfile CreateProfile(
        string mapping = "profile"
    ) => new(
        "tenant",
        "idp",
        "app",
        mapping,
        1,
        ScimIdentityResourceTypes.User,
        [new ScimFilterPath(null, "displayName", null)]);

    private sealed class Proof : IScimTargetAdministration
    {
        internal bool Valid { get; init; }

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => administrator.ActorId == Scope.ActorId;

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetStreamKey stream
        ) => administrator.ActorId == Scope.ActorId;

        public bool CanReconcile(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => CanInspect(administrator, operation);

        public Task<ScimVerifiedTargetEffect?> VerifyAppliedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimVerifiedTargetEffect?>(
            new ScimVerifiedTargetEffect(
                operation.MessageId,
                Valid
                    ? operation.Sequence
                    : 0,
                Guid.NewGuid()));
    }

    private sealed class Sandbox : IDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;

        internal Sandbox(
            ScimTestDatabase database
        )
        {
            _database = database;
            _connection = database.CreateScimConnection();
            _connection.Open();
            using var db = Open();
            db.Database.EnsureCreated();
        }

        internal Clock Clock { get; } = new();

        public void Dispose() => _connection.Dispose();

        internal TestDb Open()
        {
            var builder = new DbContextOptionsBuilder<TestDb>();
            _database.UseHost(builder, _connection);

            return new TestDb(
                builder.UseScimStore("App_")
                    .Options);
        }

        /// <summary>Opens a context on its own connection, so it can run a transaction beside another one.</summary>
        internal TestDb OpenSeparate(
            params IInterceptor[] interceptors
        ) => OpenLogged(null, interceptors);

        /// <summary>Opens a context on its own connection that writes its log entries to the given factory.</summary>
        internal TestDb OpenLogged(
            ILoggerFactory? log,
            params IInterceptor[] interceptors
        )
        {
            var builder = new DbContextOptionsBuilder<TestDb>();
            _database.UseHost(builder);

            return new TestDb(
                builder
                    .UseScimStore("App_")
                    .AddInterceptors(interceptors)
                    .UseLoggerFactory(log)
                    .Options);
        }

        internal EfScimStore<TestDb> Store(
            TestDb db,
            ScimDeliveryProfile profile
        ) => new(db, new ScimUserNamePreparation(), Clock, [], [new ScimDeliveryMapping<TestDb>(profile)]);

        internal EfScimDeliveryDispatcher<TestDb> Dispatch(
            TestDb db,
            ScimDeliveryProfile profile,
            Receiver receiver
        ) => new(Store(db, profile), profile, receiver, Clock, new ScimDeliveryOptions());
    }

    private sealed class TestDb : DbContext
    {
        public TestDb(
            DbContextOptions<TestDb> options
        ) : base(options) { }

        public DbSet<ResumeDecision> Decisions => Set<ResumeDecision>();
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(
            2025,
            1,
            1,
            0,
            0,
            0,
            TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        internal void Advance(
            TimeSpan by
        ) => _now += by;
    }

    private sealed class FailingMapping : IScimResourceMapping<TestDb>
    {
        public Task StageAsync(
            TestDb context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Failed mapping.");
    }

    private sealed class Receiver : IScimTargetReceiver
    {
        internal List<ScimTargetOperation> Calls { get; } = [];
        internal HashSet<string> Effects { get; } = [];
        internal List<string?> Labels { get; } = [];

        /// <summary>Gets or sets the process that ends right after the effect of a delivery.</summary>
        internal CancellationTokenSource? CrashingProcess { get; set; }

        /// <summary>Gets or sets what the authorization check does instead of answering at once.</summary>
        internal Func<CancellationToken, Task<bool>>? Authorize { get; set; }

        /// <summary>Gets or sets how the receiver answers a message instead of with its fixed outcome.</summary>
        internal Func<ScimTargetOperation, CancellationToken, Task<ScimTargetResult>>? Respond { get; set; }

        internal bool Authorized { get; init; } = true;
        internal bool Safe { get; init; } = true;
        internal ScimTargetResult Outcome { get; set; } = new(ScimTargetOutcome.Confirmed);
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? Hold { get; init; }

        public bool CanRepeatUnknown => Safe;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Authorize?.Invoke(cancellationToken)
            ?? Task.FromResult(Authorized && operation is { Tenant: "tenant", Source: "idp", Target: "app" });

        public async Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            Calls.Add(operation);
            if (Outcome.Outcome == ScimTargetOutcome.Confirmed)
            {
                Effects.Add(operation.MessageId);
            }

            Labels.Add(
                values.TryGetProperty(ScimIdentitySchemas.User.Id + ":displayName", out var label)
                    ? label.GetString()
                    : null);

            Started.TrySetResult();
            if (Hold is not null)
            {
                await Hold.Task.WaitAsync(cancellationToken);
            }

            if (CrashingProcess is not null)
            {
                await CrashingProcess.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Respond is null
                ? Outcome
                : await Respond(operation, cancellationToken);
        }
    }
}
