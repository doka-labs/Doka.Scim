namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCollectionBindingSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimCollectionBindingSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FirstWritersOfTwoEndpointsRace_OneCreatesAndTheOtherGets503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var binding = await CollectionBinding.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var results = await binding.RaceAsync(TestCancellationToken);

        // Assert
        Assert.Equal([201, 503], results.Order());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FirstWritersOfTwoEndpointsRace_StoreTheResourceUnderTheWinningEndpoint(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var binding = await CollectionBinding.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var results = await binding.RaceAsync(TestCancellationToken);

        // Assert
        var stored = await binding
            .Observer
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(
            binding.Winner(results)
                .Endpoint,
            stored.ResourceEndpoint);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CollectionWithARowUnderAnotherEndpoint_Throws503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var binding = await CollectionBinding.StartAsync(Server, databaseLevel, efLevel);
        var winner = await binding.ArrangeMixedRowsAsync(TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => binding.CreateAsync(
            binding.Observer,
            ScimCollectionBindingValues.CollectionBinding.Scope,
            winner,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CollectionWithARowUnderAnotherEndpoint_JournalsNothingNew(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var binding = await CollectionBinding.StartAsync(Server, databaseLevel, efLevel);
        var winner = await binding.ArrangeMixedRowsAsync(TestCancellationToken);

        // Act
        _ = await Record.ExceptionAsync(() => binding.CreateAsync(
            binding.Observer,
            ScimCollectionBindingValues.CollectionBinding.Scope,
            winner,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            2,
            await binding
                .Observer
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_LastWitnessDeletedAndRemountedBeforeTheTransaction_Throws503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var binding = await CollectionBinding.StartAsync(Server, databaseLevel, efLevel);
        var remount = await binding.ArrangeRemountBeforeTransactionAsync(TestCancellationToken);
        await using var delayed = binding.Open(remount);

        // Act
        var error = await Record.ExceptionAsync(() => binding.CreateAsync(
            delayed,
            ScimCollectionBindingValues.CollectionBinding.Moving,
            binding.Left,
            TestCancellationToken));

        // Assert
        Assert.True(remount.Ran);
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_LastWitnessDeletedAndRemounted_KeepsTheRemountedEndpointWithItsJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var binding = await CollectionBinding.StartAsync(Server, databaseLevel, efLevel);
        var remount = await binding.ArrangeRemountBeforeTransactionAsync(TestCancellationToken);
        await using var delayed = binding.Open(remount);

        // Act
        _ = await Record.ExceptionAsync(() => binding.CreateAsync(
            delayed,
            ScimCollectionBindingValues.CollectionBinding.Moving,
            binding.Left,
            TestCancellationToken));

        // Assert
        var current = await binding
            .Observer
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .SingleAsync(
                row => row.SourceId == ScimCollectionBindingValues.CollectionBinding.Moving.SourceId,
                TestCancellationToken);

        Assert.Equal(binding.Right.Endpoint, current.ResourceEndpoint);
        Assert.Equal(
            3,
            await binding
                .Observer
                .Set<ScimJournalEntry>()
                .CountAsync(
                    row => row.SourceId == ScimCollectionBindingValues.CollectionBinding.Moving.SourceId,
                    TestCancellationToken));
    }

    /// <summary>
    /// One resource type name served at two endpoints, left and right, of the same schema; the first write of an
    /// inventory binds the type name to the endpoint it used. The type is either a host-defined asset type with a
    /// custom schema or the core user type.
    /// </summary>
    private sealed class CollectionBinding : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly DbContextOptions _options;

        private readonly ScimSchemaDefinition _schema = new(
            "urn:example:Asset",
            "Asset",
            [new ScimAttributeDefinition("label", ScimAttributeType.Text)]);

        private readonly bool _users;

        private CollectionBinding(
            ScimTestDatabase database,
            bool users
        )
        {
            _database = database;
            _users = users;
            _options = database
                .UseHost(new DbContextOptionsBuilder())
                .UseScimStore("Org_")
                .Options;

            Observer = new DbContext(_options);
            var user = ScimIdentityResourceTypes.User;
            Left = users
                ? user
                : new ScimResourceTypeDefinition("Asset", "/Assets", _schema);

            Right = users
                ? new ScimResourceTypeDefinition(user.Name, "/OtherUsers", user.BaseSchema, user.Extensions)
                : new ScimResourceTypeDefinition("Asset", "/OtherAssets", _schema);
        }

        internal DbContext Observer { get; }

        internal ScimResourceTypeDefinition Left { get; }

        internal ScimResourceTypeDefinition Right { get; }

        /// <summary>Gets whether the engine protects decisions with locking reads.</summary>
        internal bool HasLockingReads => ScimDecisionGate.HasLockingReads(_database);

        public async ValueTask DisposeAsync()
        {
            await Observer.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<CollectionBinding> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool users = false
        )
        {
            var binding = new CollectionBinding(
                await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken),
                users);

            await binding
                .Observer
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(TestCancellationToken);

            return binding;
        }

        internal DbContext Open(
            params IInterceptor[] interceptors
        ) => new(
            new DbContextOptionsBuilder(_options).AddInterceptors(interceptors)
                .Options);

        internal Task<ScimResourceSnapshot> CreateAsync(
            DbContext db,
            ScimProvisioningScope source,
            ScimResourceTypeDefinition type,
            CancellationToken cancellationToken
        )
        {
            var input = _users
                ? JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        userName = "user-"
                            + Guid
                                .NewGuid()
                                .ToString("N"),
                    })
                : JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { _schema.Id },
                        label = "fixture",
                    });

            return Store(db)
                .CreateAsync(source, type, ScimResourceInputValidator.Parse(input, type), cancellationToken);
        }

        /// <summary>
        /// Lets the first writers of both endpoints start together and returns left and right status.
        /// </summary>
        internal async Task<int[]> RaceAsync(
            CancellationToken cancellationToken
        )
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var races = new[]
            {
                WriteFirstAsync(Left, start.Task, cancellationToken),
                WriteFirstAsync(Right, start.Task, cancellationToken),
            };

            start.SetResult();

            return await Task.WhenAll(races);
        }

        internal ScimResourceTypeDefinition Winner(
            int[] results
        ) => results[0] == 201
            ? Left
            : Right;

        /// <summary>
        /// Lets the race bind the collection, creates a second resource at the winning endpoint and moves that row to
        /// the other endpoint, as a row written before the collection moved holds it; returns the winning endpoint.
        /// </summary>
        internal async Task<ScimResourceTypeDefinition> ArrangeMixedRowsAsync(
            CancellationToken cancellationToken
        )
        {
            var winner = Winner(await RaceAsync(cancellationToken));
            var other = ReferenceEquals(winner, Left)
                ? Right
                : Left;

            var moved = (await CreateAsync(
                    Observer,
                    ScimCollectionBindingValues.CollectionBinding.Scope,
                    winner,
                    cancellationToken))
                .Resource
                .GetProperty("id")
                .GetString();

            var otherKey = ScimIdentityReservation.KeyFor(other.Name, _schema.Id, other.Endpoint);
            await Observer
                .Set<ScimResourceRecord>()
                .Where(row => row.Id == moved)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(row => row.ResourceEndpoint, other.Endpoint)
                        .SetProperty(row => row.EndpointKey, otherKey),
                    cancellationToken);

            return winner;
        }

        /// <summary>
        /// Creates the only resource of the moving inventory at the left endpoint and returns an interceptor that,
        /// before the next transaction starts, deletes it and creates one at the right endpoint.
        /// </summary>
        internal async Task<RemountBeforeTransaction> ArrangeRemountBeforeTransactionAsync(
            CancellationToken cancellationToken
        )
        {
            var id = await CreateOnlyAsync(cancellationToken);

            return new RemountBeforeTransaction(async () =>
            {
                await using var concurrent = new DbContext(_options);
                await RemountAsync(concurrent, id, cancellationToken);
            });
        }

        /// <summary>
        ///     Creates the only resource of the moving inventory at the left endpoint and returns its id.
        /// </summary>
        internal async Task<string> CreateOnlyAsync(
            CancellationToken cancellationToken
        ) => (await CreateAsync(
                Observer,
                ScimCollectionBindingValues.CollectionBinding.Moving,
                Left,
                cancellationToken))
            .Resource
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The resource has no id.");

        /// <summary>Lists the distinct endpoints the rows of the given source are bound to.</summary>
        internal Task<List<string>> EndpointsAsync(
            ScimProvisioningScope source,
            CancellationToken cancellationToken
        ) => Observer
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.SourceId == source.SourceId)
            .Select(row => row.ResourceEndpoint)
            .Distinct()
            .ToListAsync(cancellationToken);

        /// <summary>Deletes the left resource of the moving inventory and creates one at the right endpoint.</summary>
        internal async Task RemountAsync(
            DbContext db,
            string id,
            CancellationToken cancellationToken
        )
        {
            await Store(db)
                .DeleteAsync(ScimCollectionBindingValues.CollectionBinding.Moving, Left, id, null, cancellationToken);

            await CreateAsync(db, ScimCollectionBindingValues.CollectionBinding.Moving, Right, cancellationToken);
        }

        private static EfScimStore<DbContext> Store(
            DbContext db
        ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, []);

        private async Task<int> WriteFirstAsync(
            ScimResourceTypeDefinition type,
            Task start,
            CancellationToken cancellationToken
        )
        {
            await using var db = new DbContext(_options);
            await start;
            try
            {
                await CreateAsync(db, ScimCollectionBindingValues.CollectionBinding.Scope, type, cancellationToken);
                return 201;
            }
            catch (ScimProtocolException failure)
            {
                return failure.Status;
            }
        }
    }

    /// <summary>Runs an action once, right before the first transaction of the context starts.</summary>
    private sealed class RemountBeforeTransaction : DbTransactionInterceptor
    {
        private readonly Func<Task> _action;

        public RemountBeforeTransaction(
            Func<Task> action
        )
        {
            _action = action;
        }

        internal bool Ran { get; private set; }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Ran)
            {
                Ran = true;
                await _action();
            }

            return result;
        }
    }
}
