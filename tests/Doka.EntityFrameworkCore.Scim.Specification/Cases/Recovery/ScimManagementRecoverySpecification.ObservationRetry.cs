namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManagementRecoverySpecification<TServer>
{
    private const string BusyInventory = "The provisioning inventory is busy.";

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_SerializationConflictOnce_ReadsAgainAndReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var conflict = new ScimFirstCommandFailure(IsResumeTargetRead, () => new ScimSerializationConflict());
        await using var run = await ObservationRun.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            builder => builder.AddInterceptors(conflict));

        // Act
        var progress = await run.Service.ReadAsync(Scope, Guid.NewGuid(), TestCancellationToken);

        // Assert
        Assert.Empty(progress);
        Assert.Equal(2, conflict.Matches);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_SerializationConflictUnderARetryingHostStrategy_Returns503WithoutReadingAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var conflict = new ScimFirstCommandFailure(IsResumeTargetRead, () => new ScimSerializationConflict());
        await using var run = await ObservationRun.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            builder => builder
                .ReplaceService<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>()
                .AddInterceptors(conflict));

        // Act
        var error = await Record.ExceptionAsync(() => run.Service.ReadAsync(
            Scope,
            Guid.NewGuid(),
            TestCancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.Equal((503, null, BusyInventory), (rejected.Status, rejected.ScimType, rejected.Message));
        Assert.Equal(1, conflict.Matches);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_SerializationConflictOnce_CountsTheConflictAndTheRepeat(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var conflict = new ScimFirstCommandFailure(IsResumeTargetRead, () => new ScimSerializationConflict());
        await using var run = await ObservationRun.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            builder => builder.AddInterceptors(conflict));

        using var telemetry = new ScimTelemetryCapture();

        // Act
        await run.Service.ReadAsync(Scope, Guid.NewGuid(), TestCancellationToken);

        // Assert
        Assert.Equal(
            (1L, 1L),
            (telemetry.Count("doka.scim.store.conflicts", "serialization"),
                telemetry.Count("doka.scim.store.repeats", "observation")));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_SerializationConflictOnce_RecordsTheFailedAndTheRepeatedUnitInTheCallersTrace(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var conflict = new ScimFirstCommandFailure(IsResumeTargetRead, () => new ScimSerializationConflict());
        await using var run = await ObservationRun.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            builder => builder.AddInterceptors(conflict));

        using var telemetry = new ScimTelemetryCapture();

        // Act
        await run.Service.ReadAsync(Scope, Guid.NewGuid(), TestCancellationToken);

        // Assert
        Assert.Equal(
            [ActivityStatusCode.Error, ActivityStatusCode.Unset],
            telemetry
                .Activities
                .Where(activity => activity.OperationName == "scim.store.unit")
                .Select(activity => activity.Status)
                .ToArray());
    }

    private static bool IsResumeTargetRead(
        string command
    ) => command
            .TrimStart()
            .StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimResumeTargets", StringComparison.Ordinal);

    /// <summary>A recovery service on its own database whose host options a test can extend.</summary>
    private sealed class ObservationRun : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly Db _db;

        private ObservationRun(
            ScimTestDatabase database,
            DbConnection connection,
            Db db
        )
        {
            _database = database;
            _connection = connection;
            _db = db;
        }

        internal EfScimManagementRecovery<Db> Service => CreateService(_db, new Compensation { Available = true });

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<ObservationRun> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            Action<DbContextOptionsBuilder<Db>> configure
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var builder = HostBuilder<Db>(database, connection)
                .UseScimStore("Resume_");

            configure(builder);
            var db = new Db(builder.Options);
            await db.Database.EnsureCreatedAsync(TestCancellationToken);

            return new ObservationRun(database, connection, db);
        }
    }
}
