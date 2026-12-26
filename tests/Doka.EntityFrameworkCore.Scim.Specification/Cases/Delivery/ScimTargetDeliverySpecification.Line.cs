namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    /// <summary>
    /// One delivery pipeline from a user store to an application, with doubles for its receiver, its recovery host
    /// and its incident sink, and with the log of its workers.
    /// </summary>
    private sealed class DeliveryLine : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly List<TestDb> _opened = [];

        private DeliveryLine(
            ScimTestDatabase database,
            ScimDeliveryOptions options
        )
        {
            _database = database;
            Options = options;
            Sandbox = new Sandbox(database);
            Db = Open();
        }

        /// <summary>Exceeds every delay between the five default attempts and stays inside their budget.</summary>
        internal static TimeSpan LongestDefaultDelay => TimeSpan.FromSeconds(10);

        internal Sandbox Sandbox { get; }

        internal TestDb Db { get; }

        /// <summary>Gets or sets the policy of every worker created after the assignment.</summary>
        internal ScimDeliveryOptions Options { get; set; }

        /// <summary>Gets or sets the released fields of the stores and workers created after the assignment.</summary>
        internal ScimDeliveryProfile Profile { get; set; } = CreateAccountProfile();

        internal Receiver Receiver { get; private init; } = new();

        internal Repairs Repairs { get; } = new();

        internal Notices Notices { get; set; } = new();

        internal DeliveryLog Log { get; } = new();

        internal Clock Clock => Sandbox.Clock;

        public async ValueTask DisposeAsync()
        {
            foreach (var context in _opened)
            {
                await context.DisposeAsync();
            }

            Sandbox.Dispose();
            await _database.DisposeAsync();
        }

        internal static async Task<DeliveryLine> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            ScimDeliveryOptions? options = null,
            bool safeReplay = true
        ) => new(
            await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken),
            options ?? new ScimDeliveryOptions()) { Receiver = new Receiver { Safe = safeReplay } };

        /// <summary>Opens a context on its own connection, as a separate worker process would.</summary>
        internal TestDb Open(
            params IInterceptor[] interceptors
        )
        {
            var context = Sandbox.OpenLogged(Log, interceptors);
            _opened.Add(context);

            return context;
        }

        internal EfScimDeliveryDispatcher<TestDb> Worker(
            TestDb? context = null,
            IScimIncidentSink? sink = null
        ) => new(
            Sandbox.Store(context ?? Db, Profile),
            Profile,
            Receiver,
            Clock,
            Options,
            Repairs,
            sink ?? Notices);

        internal async Task<string> CreateUserAsync(
            string name,
            bool active = true
        ) => (await Sandbox
            .Store(Db, Profile)
            .CreateUserAsync(Scope, new ScimUserCreate(name, Active: active), TestCancellationToken)).Id;

        /// <summary>Creates a user whose deactivation the receiver refuses, and blocks its message.</summary>
        internal async Task<string> ArrangeBlockedDeactivationAsync(
            string name = "alice"
        )
        {
            Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Permanent);
            var id = await CreateUserAsync(name, active: false);
            await Worker()
                .DispatchAsync(TestCancellationToken);

            return id;
        }

        internal Task DeleteUserAsync(
            string id
        ) => Sandbox
            .Store(Db, Profile)
            .DeleteAsync(Scope, ScimIdentityResourceTypes.User, id, null, TestCancellationToken);

        /// <summary>Runs passes of one worker, each after the longest delay between five attempts.</summary>
        internal async Task<ScimDeliveryProgress[]> DispatchRepeatedlyAsync(
            int passes
        )
        {
            var worker = Worker();
            var progress = new ScimDeliveryProgress[passes];
            for (var pass = 0; pass < passes; pass++)
            {
                progress[pass] = await worker.DispatchAsync(TestCancellationToken);
                Clock.Advance(LongestDefaultDelay);
            }

            return progress;
        }

        internal Task<ScimDeliveryMessage> ReadMessageAsync(
            long sequence = 1
        ) => Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(message => message.Sequence == sequence, TestCancellationToken);

        internal Task<ScimRecoveryRecord> ReadRecoveryAsync() => Db
            .Set<ScimRecoveryRecord>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        /// <summary>Counts the messages the store still keeps.</summary>
        internal Task<int> CountMessagesAsync() => Db
            .Set<ScimDeliveryMessage>()
            .CountAsync(TestCancellationToken);

        internal async Task<ScimTargetDeliveryStatus> InspectAsync(
            string messageId
        ) => await Worker()
                .InspectAsync(Scope, messageId, new Proof(), TestCancellationToken)
            ?? throw new InvalidOperationException("The message cannot be inspected.");
    }

    /// <summary>Authorizes and proves every repair unless a case answers differently.</summary>
    private sealed class Repairs : IScimTargetRecovery
    {
        internal List<ScimRepairRequest> Requests { get; } = [];

        internal List<IReadOnlyList<ScimRepairItem>> Inputs { get; } = [];

        internal Func<ScimRepairRequest, CancellationToken, Task<ScimRepairProof?>>? Respond { get; set; }

        public Task<bool> IsAuthorizedAsync(
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task<ScimRepairProof?> RepairAsync(
            ScimRepairRequest request,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        )
        {
            Requests.Add(request);
            Inputs.Add(inputs);

            return Respond?.Invoke(request, cancellationToken) ?? Task.FromResult<ScimRepairProof?>(Prove(request));
        }

        public bool CanManage(
            ScimProvisioningScope administrator,
            ScimTargetOperation affected
        ) => administrator.ActorId == Scope.ActorId;

        internal static ScimRepairProof Prove(
            ScimRepairRequest request
        ) => new(
            request.RecoveryId,
            request.Last.Sequence,
            request.PolicyRevision,
            Guid.NewGuid(),
            Guid.NewGuid(),
            request.Requested,
            request.Last.ResourceRevision,
            !request.Last.Deleted);
    }

    /// <summary>Records the delivery events of the workers.</summary>
    private sealed class DeliveryLog : ILoggerFactory, ILogger
    {
        private readonly ConcurrentQueue<(int Event, string Text)> _entries = new();

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public bool IsEnabled(
            LogLevel logLevel
        ) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => _entries.Enqueue((eventId.Id, formatter(state, exception)));

        public ILogger CreateLogger(
            string categoryName
        ) => this;

        public void AddProvider(
            ILoggerProvider provider
        ) { }

        public void Dispose() { }

        /// <summary>Returns the texts of one event in their order.</summary>
        internal string[] Texts(
            int eventId
        ) => _entries
            .Where(entry => entry.Event == eventId)
            .Select(entry => entry.Text)
            .ToArray();
    }
}
