namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OneOfTwoTargetsFailsPermanently_ConfirmsTheOther(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pair = await TargetPair.StartAsync(Server, databaseLevel, efLevel);
        pair.App.Outcome = new ScimTargetResult(ScimTargetOutcome.Permanent);
        await pair.AppWorker.DispatchAsync(TestCancellationToken);

        // Act
        await pair.PayrollWorker.DispatchAsync(TestCancellationToken);

        // Assert
        var messages = await pair.ReadAsync();
        Assert.Equal(
            (ScimDeliveryState.Blocked, ScimDeliveryState.Confirmed),
            (messages["app"].State, messages["payroll"].State));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OneOfTwoTargetsEndsUnknown_KeepsOnlyItsPayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pair = await TargetPair.StartAsync(Server, databaseLevel, efLevel);
        pair.App.Outcome = new ScimTargetResult(ScimTargetOutcome.Unknown);
        await pair.AppWorker.DispatchAsync(TestCancellationToken);

        // Act
        await pair.PayrollWorker.DispatchAsync(TestCancellationToken);

        // Assert
        var messages = await pair.ReadAsync();
        Assert.NotNull(messages["app"].Payload);
        Assert.Null(messages["payroll"].Payload);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_UnknownTargetConfirmsLater_RemovesItsPayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pair = await TargetPair.StartAsync(Server, databaseLevel, efLevel);
        pair.App.Outcome = new ScimTargetResult(ScimTargetOutcome.Unknown);
        await pair.AppWorker.DispatchAsync(TestCancellationToken);
        await pair.PayrollWorker.DispatchAsync(TestCancellationToken);
        pair.App.Outcome = new ScimTargetResult(ScimTargetOutcome.Confirmed);
        pair.Clock.Advance(DeliveryLine.LongestDefaultDelay);

        // Act
        await pair.AppWorker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.All((await pair.ReadAsync()).Values, message => Assert.Null(message.Payload));
    }

    /// <summary>One user released to two targets, each with its own receiver and worker.</summary>
    private sealed class TargetPair : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly TestDb _db;
        private readonly Sandbox _sandbox;
        private readonly EfScimStore<TestDb> _store;

        private TargetPair(
            ScimTestDatabase database
        )
        {
            _database = database;
            _sandbox = new Sandbox(database);
            _db = _sandbox.Open();
            var app = Profile("app");
            var payroll = Profile("payroll");
            _store = new EfScimStore<TestDb>(
                _db,
                new ScimUserNamePreparation(),
                _sandbox.Clock,
                [],
                [new ScimDeliveryMapping<TestDb>(app), new ScimDeliveryMapping<TestDb>(payroll)]);

            AppWorker = Worker(app, App);
            PayrollWorker = Worker(payroll, new Receiver { Authorize = _ => Task.FromResult(true) });
        }

        internal Receiver App { get; } = new();

        internal EfScimDeliveryDispatcher<TestDb> AppWorker { get; }

        internal EfScimDeliveryDispatcher<TestDb> PayrollWorker { get; }

        internal Clock Clock => _sandbox.Clock;

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            _sandbox.Dispose();
            await _database.DisposeAsync();
        }

        internal static async Task<TargetPair> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var pair = new TargetPair(await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));
            await pair._store.CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

            return pair;
        }

        /// <summary>Returns the stored message of each target.</summary>
        internal async Task<Dictionary<string, ScimDeliveryMessage>> ReadAsync() => await _db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .ToDictionaryAsync(message => message.Target, TestCancellationToken);

        private static ScimDeliveryProfile Profile(
            string target
        ) => new(
            "tenant",
            "idp",
            target,
            "profile",
            1,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "displayName", null)]);

        private EfScimDeliveryDispatcher<TestDb> Worker(
            ScimDeliveryProfile profile,
            Receiver receiver
        ) => new(_store, profile, receiver, _sandbox.Clock, new ScimDeliveryOptions());
    }
}
