namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReadBacklogAsync_NoMessages_ReturnsTheEmptyBacklog(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        await using var pipeline = new BacklogPipeline(database, sandbox, db);

        // Act
        var backlog = await pipeline.Inspector.ReadBacklogAsync(TestCancellationToken);

        // Assert
        Assert.IsType<IScimDeliveryBacklogInspector>(pipeline.Resolved, exactMatch: false);
        Assert.Equal(ScimTargetDeliverySpecificationValues.EmptyBacklog, backlog);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadBacklogAsync_TerminalMessagesAndForeignPipelines_ReturnsTheEmptyBacklog(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        await using var pipeline = new BacklogPipeline(database, sandbox, db);
        await pipeline.SeedClosedAndForeignAsync(TestCancellationToken);

        // Act
        var backlog = await pipeline.Inspector.ReadBacklogAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetDeliverySpecificationValues.EmptyBacklog, backlog);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadBacklogAsync_OpenMessagesOnItsOwnPipeline_AggregatesThemInOneQueryWithoutMessageColumns(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        await using var pipeline = new BacklogPipeline(database, sandbox, db);
        await pipeline.SeedClosedAndForeignAsync(TestCancellationToken);
        await pipeline.SeedOpenAsync(TestCancellationToken);
        pipeline.Commands.Reads.Clear();

        // Act
        var actual = await pipeline.Inspector.ReadBacklogAsync(TestCancellationToken);

        // Assert
        Assert.Equal(new ScimDeliveryBacklog(1, 1, 1, 1, (long)int.MaxValue + 5, TimeSpan.FromMinutes(8)), actual);
        Assert.Equal(4, actual.Open);
        var sql = Assert.Single(pipeline.Commands.Reads);
        Assert.Contains("GROUP BY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SUM(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MIN(", sql, StringComparison.OrdinalIgnoreCase);
        foreach (var column in new[]
            {
                "Payload",
                "Fields",
                "ResourceId",
                "OperationId",
                "Tenant",
                "Source",
                "Target",
            })
        {
            Assert.DoesNotContain(database.QuoteIdentifier(column), sql, StringComparison.Ordinal);
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadBacklogAsync_ClockBeforeTheOldestOpenMessage_ReportsZeroAge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        await using var pipeline = new BacklogPipeline(database, sandbox, db);
        await pipeline.SeedClosedAndForeignAsync(TestCancellationToken);
        await pipeline.SeedOpenAsync(TestCancellationToken);
        sandbox.Clock.Advance(-TimeSpan.FromHours(1));

        // Act
        var backlog = await pipeline.Inspector.ReadBacklogAsync(TestCancellationToken);

        // Assert
        Assert.Equal(TimeSpan.Zero, backlog.OldestAge);
    }

    /// <summary>A registered delivery pipeline whose backlog inspector reads through an observed context.</summary>
    private sealed class BacklogPipeline : IAsyncDisposable
    {
        private readonly TestDb _db;

        private readonly IServiceScope _lifetime;

        private readonly ScimDeliveryProfile _profile = CreateProfile();

        private readonly ServiceProvider _provider;

        private readonly TestDb _reader;
        private readonly Sandbox _sandbox;

        public BacklogPipeline(
            ScimTestDatabase database,
            Sandbox sandbox,
            TestDb db
        )
        {
            _sandbox = sandbox;
            _db = db;
            var builder = new DbContextOptionsBuilder<TestDb>();
            database.UseHost(builder, db.Database.GetDbConnection());
            var options = builder
                .UseScimStore("App_")
                .AddInterceptors(Commands)
                .Options;

            _reader = new TestDb(options);
            var services = new ServiceCollection();
            services.AddSingleton(sandbox.Store(_reader, _profile));
            services.AddSingleton<TimeProvider>(sandbox.Clock);
            services.AddSingleton(new Receiver());
            services.AddScimTargetDelivery<TestDb, Receiver>(_profile);
            _provider = services.BuildServiceProvider();
            _lifetime = _provider.CreateScope();
            Resolved = _provider
                .GetRequiredService<IScimDeliveryRegistration>()
                .Resolve(_lifetime.ServiceProvider);
        }

        public ScimQueryObserver Commands { get; } = new();

        public object Resolved { get; }

        public IScimDeliveryBacklogInspector Inspector => (IScimDeliveryBacklogInspector)Resolved;

        public async ValueTask DisposeAsync()
        {
            _lifetime.Dispose();
            await _provider.DisposeAsync();
            await _reader.DisposeAsync();
        }

        public async Task SeedClosedAndForeignAsync(
            CancellationToken cancellationToken
        )
        {
            await SeedAsync("confirmed", ScimDeliveryState.Confirmed, 5, cancellationToken);
            await SeedAsync("cancelled", ScimDeliveryState.Cancelled, 8, cancellationToken);
            await SeedAsync("superseded", ScimDeliveryState.Superseded, 13, cancellationToken);
            foreach (var (tenant, source, target, mapping) in new[]
                {
                    ("tenant", "idp", "other-target", "profile"),
                    ("Tenant", "idp", "app", "profile"),
                    ("tenant", "Idp", "app", "profile"),
                    ("tenant", "idp", "app", "different"),
                })
            {
                var foreign = new ScimDeliveryProfile(
                    tenant,
                    source,
                    target,
                    mapping,
                    1,
                    ScimIdentityResourceTypes.User,
                    [new ScimFilterPath(null, "displayName", null)]);

                var foreignScope = new ScimProvisioningScope(tenant, source, "actor");
                await _sandbox
                    .Store(_db, foreign)
                    .CreateUserAsync(
                        foreignScope,
                        new ScimUserCreate(target + mapping, DisplayName: "foreign"),
                        cancellationToken);
            }
        }

        public async Task SeedOpenAsync(
            CancellationToken cancellationToken
        )
        {
            _sandbox.Clock.Advance(TimeSpan.FromDays(2));
            await SeedAsync("waiting", ScimDeliveryState.Pending, 0, cancellationToken);
            _sandbox.Clock.Advance(TimeSpan.FromMinutes(8));
            await SeedAsync("leased", ScimDeliveryState.Claimed, 3, cancellationToken);
            await SeedAsync("blocked", ScimDeliveryState.Blocked, int.MaxValue, cancellationToken);
            await SeedAsync("unknown", ScimDeliveryState.Unknown, 2, cancellationToken);
        }

        private async Task SeedAsync(
            string name,
            ScimDeliveryState state,
            int attempts,
            CancellationToken cancellationToken
        )
        {
            var user = await _sandbox
                .Store(_db, _profile)
                .CreateUserAsync(Scope, new ScimUserCreate(name, DisplayName: name), cancellationToken);

            var updated = await _db
                .Set<ScimDeliveryMessage>()
                .Where(row => row.ResourceId == user.Id)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.State, state)
                        .SetProperty(row => row.Attempts, attempts),
                    cancellationToken);

            if (updated != 1)
            {
                throw new InvalidOperationException($"Seeding {name} updated {updated} delivery messages.");
            }
        }
    }
}
