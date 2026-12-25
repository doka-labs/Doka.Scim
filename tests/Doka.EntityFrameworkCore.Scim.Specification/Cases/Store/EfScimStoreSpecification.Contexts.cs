namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_PublicChangeToAScimUser_IsRejected(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeDeactivatedScimUserAsync(rig);

        // Act
        var error = await Record.ExceptionAsync(() => rig.Db.SaveChangesAsync(TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_RejectedPublicChangeToAScimUser_KeepsTheStoredUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var (id, _) = await ArrangeDeactivatedScimUserAsync(rig);

        // Act
        _ = await Record.ExceptionAsync(() => rig.Db.SaveChangesAsync(TestCancellationToken));

        // Assert
        var stored = await rig.Store.GetUserAsync(EfScimStoreValues.Scope, id, TestCancellationToken);
        Assert.NotNull(stored);
        Assert.Null(stored.Active);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_LocalRowAfterARejectedScimUserChange_SavesTheLocalRow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var (_, saved) = await ArrangeDeactivatedScimUserAsync(rig);
        _ = await Record.ExceptionAsync(() => rig.Db.SaveChangesAsync(TestCancellationToken));
        rig.Db.Entry(saved)
            .State = EntityState.Detached;

        rig.Db.Users.Add(new LocalUser { Name = "local" });

        // Act
        var written = await rig.Db.SaveChangesAsync(TestCancellationToken);

        // Assert
        Assert.Equal(1, written);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_ConcurrentEquivalentNamesInOneSource_CommitOneAndRejectTheOtherAsNotUnique(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await CreateSchemaAsync(database);

        // Act
        var statuses = await RaceEquivalentNamesAsync(new CaseContexts(database));

        // Assert
        Assert.Equal([201, 409], statuses.Order());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_EquivalentNameInAnotherSource_ClaimsItsOwnIdentity(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await CreateSchemaAsync(database);
        await RaceEquivalentNamesAsync(new CaseContexts(database));
        await using var connection = database.CreateScimConnection();
        await using var db = Context(database, connection);

        // Act
        await CreateStore(db)
            .CreateUserAsync(
                new ScimProvisioningScope("tenant", "source-two", "actor"),
                new ScimUserCreate("alice"),
                TestCancellationToken);

        // Assert
        Assert.Equal(
            2,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            2,
            await db
                .Set<ScimIdentityReservation>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_PooledContextAfterAFailedMapping_IsQuarantined(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pool = await PooledHost.StartAsync(Server, databaseLevel, efLevel);
        await pool.FailCapturingMappingAsync();

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(pool.FirstContext)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("quarantined"), TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_CapturedReservationOnTheResetPooledContext_IsRejected(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pool = await PooledHost.StartAsync(Server, databaseLevel, efLevel);
        var recovered = await pool.ArrangeRecoveredAsync();
        recovered.Add(pool.Captured);

        // Act
        var error = await Record.ExceptionAsync(() => recovered.SaveChangesAsync(TestCancellationToken));

        // Assert
        Assert.Equal(pool.Instance, recovered.ContextId.InstanceId);
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_ResetPooledContext_ClaimsOnlyTheNewIdentityInItsInventory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pool = await PooledHost.StartAsync(Server, databaseLevel, efLevel);
        var recovered = await pool.ArrangeRecoveredAsync();
        recovered.Add(pool.Captured);
        _ = await Record.ExceptionAsync(() => recovered.SaveChangesAsync(TestCancellationToken));
        recovered.Entry(pool.Captured)
            .State = EntityState.Detached;

        // Act
        var fresh = await CreateStore(recovered)
            .CreateUserAsync(
                new ScimProvisioningScope("tenant-two", "source", "actor"),
                new ScimUserCreate("new-lease"),
                TestCancellationToken);

        // Assert
        Assert.Null(
            await CreateStore(recovered)
                .GetUserAsync(EfScimStoreValues.Scope, fresh.Id, TestCancellationToken));

        Assert.Equal(
            1,
            await recovered
                .Set<ScimIdentityReservation>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>Creates a user, loads its row through the public set and deactivates it there.</summary>
    private static async Task<(string Id, ScimUser Saved)> ArrangeDeactivatedScimUserAsync(
        HostRig rig
    )
    {
        var result = await rig.Store.CreateUserAsync(
            EfScimStoreValues.Scope,
            new ScimUserCreate("Name"),
            TestCancellationToken);

        rig.Db.ChangeTracker.Clear();
        var saved = await rig
            .Db
            .Set<ScimUser>()
            .SingleAsync(TestCancellationToken);

        rig
            .Db
            .Entry(saved)
            .Property(row => row.Active)
            .CurrentValue = false;

        return (result.Id, saved);
    }

    private static async Task CreateSchemaAsync(
        ScimTestDatabase database
    )
    {
        await using var setup = database.CreateScimConnection();
        await using var db = Create(database, setup);
        await db.Database.EnsureCreatedAsync(TestCancellationToken);
    }

    /// <summary>Creates Alice and ALICE in one source at the same moment, each on a connection of its own.</summary>
    private static async Task<int[]> RaceEquivalentNamesAsync(
        CaseContexts contexts
    )
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var results = EfScimStoreValues
            .EquivalentNames
            .Select(name => Task.Run(
                async () =>
                {
                    await start.Task;
                    await using var connection = contexts.Connect();
                    await using var db = contexts.Open(connection);
                    try
                    {
                        await CreateStore(db)
                            .CreateUserAsync(EfScimStoreValues.Scope, new ScimUserCreate(name), TestCancellationToken);

                        return 201;
                    }
                    catch (ScimProtocolException ex) when (ex is { Status: 409, ScimType: "uniqueness" })
                    {
                        return 409;
                    }
                },
                TestCancellationToken))
            .ToArray();

        start.SetResult();

        return await Task.WhenAll(results);
    }

    /// <summary>
    /// A pool of exactly one host context; its first lease captures the identity reservation of a failing mapping,
    /// and its second lease is the same context after the pool reset it.
    /// </summary>
    private sealed class PooledHost : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ServiceProvider _container;
        private readonly ScimTestDatabase _database;
        private readonly AsyncServiceScope _first;
        private ScimIdentityReservation? _captured;
        private AsyncServiceScope? _second;

        private PooledHost(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            var services = new ServiceCollection();
            services.AddDbContextPool<HostContext>(builder => database.UseHost(builder, connection), poolSize: 1);
            services.AddScimResourceStore<HostContext>("Pool_");
            _container = services.BuildServiceProvider();
            _first = _container.CreateAsyncScope();
            FirstContext = _first.ServiceProvider.GetRequiredService<HostContext>();
            Instance = FirstContext.ContextId.InstanceId;
        }

        internal HostContext FirstContext { get; }

        internal Guid Instance { get; }

        internal ScimIdentityReservation Captured
            => _captured ?? throw new InvalidOperationException("The mapping captured no reservation.");

        public async ValueTask DisposeAsync()
        {
            if (_second is { } second)
            {
                await second.DisposeAsync();
            }

            await _first.DisposeAsync();
            await _container.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<PooledHost> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var pool = new PooledHost(database, Open(database));
            await pool.FirstContext.Database.EnsureCreatedAsync(TestCancellationToken);
            pool.FirstContext.Users.Add(new LocalUser { Name = "existing" });
            await pool.FirstContext.SaveChangesAsync(TestCancellationToken);

            return pool;
        }

        /// <summary>Creates a user through a mapping that captures its reservation and then fails.</summary>
        internal async Task FailCapturingMappingAsync()
        {
            var failure = new Mapping((context, _, _, _) =>
            {
                _captured = context
                    .ChangeTracker
                    .Entries<ScimIdentityReservation>()
                    .Single()
                    .Entity;

                throw new InvalidOperationException("Fail after capturing the ephemeral claim.");
            });

            _ = await Record.ExceptionAsync(() => CreateStore(FirstContext, failure)
                .CreateUserAsync(EfScimStoreValues.Scope, new ScimUserCreate("rollback"), TestCancellationToken));
        }

        /// <summary>
        /// Fails the mapping, lets the quarantined context refuse another write, returns it to the pool and leases it
        /// again.
        /// </summary>
        internal async Task<HostContext> ArrangeRecoveredAsync()
        {
            await FailCapturingMappingAsync();
            _ = await Record.ExceptionAsync(() => CreateStore(FirstContext)
                .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("quarantined"), TestCancellationToken));

            return await LeaseAgainAsync();
        }

        /// <summary>Returns the context to the pool and leases it again.</summary>
        internal async Task<HostContext> LeaseAgainAsync()
        {
            await _first.DisposeAsync();
            var second = _container.CreateAsyncScope();
            _second = second;

            return second.ServiceProvider.GetRequiredService<HostContext>();
        }
    }
}
