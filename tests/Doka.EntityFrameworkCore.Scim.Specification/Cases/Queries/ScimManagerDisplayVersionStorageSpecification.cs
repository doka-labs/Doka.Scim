namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimManagerDisplayVersionStorageSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimManagerDisplayVersionStorageSpecification(
        TServer server
    ) : base(server) { }

    private static string ManagerName => $"M\"A\\B{(char)0x0301}<\U0001f600>";

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ManagerDisplayName_StoresItsExactJsonSuffix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var created = await lab.Store.CreateAsync(
            ScimManagerDisplayVersionStorageValues.Scope,
            ScimManagerDisplayVersionStorageValues.Type,
            Input("chief", ManagerName),
            cancellationToken);

        // Assert
        var id = created
            .Resource
            .GetProperty("id")
            .GetString();

        Assert.Equal(JsonSerializer.Serialize(ManagerName) + "]", await lab.ReadSuffixAsync(id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_NewManagerDisplayName_StoresItsSuffix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var boss = await lab.CreateManagersAsync(cancellationToken);

        // Act
        await lab.Store.ReplaceAsync(
            ScimManagerDisplayVersionStorageValues.Scope,
            ScimManagerDisplayVersionStorageValues.Type,
            boss,
            Input("chief", "new"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(JsonSerializer.Serialize("new") + "]", await lab.ReadSuffixAsync(boss, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ManagerDisplayNameRemoved_ClearsItsSuffix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var boss = await lab.CreateManagersAsync(cancellationToken);

        // Act
        await lab.Store.ReplaceAsync(
            ScimManagerDisplayVersionStorageValues.Scope,
            ScimManagerDisplayVersionStorageValues.Type,
            boss,
            Input("chief", null),
            null,
            cancellationToken);

        // Assert
        Assert.Null(await lab.ReadSuffixAsync(boss, cancellationToken));
    }

    private static ScimResourceInput Input(
        string login,
        string? display
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimManagerDisplayVersionStorageValues.Type.BaseSchema.Id },
                userName = login,
                displayName = display,
            }),
        ScimManagerDisplayVersionStorageValues.Type);

    private static DbContextOptionsBuilder<TContext> HostBuilder<TContext>(
        ScimTestDatabase database,
        DbConnection connection
    )
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.UseHost(builder, connection);

        return builder;
    }

    private async Task<ManagerDisplayLab> CreateLabAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lab = new ManagerDisplayLab(database);
        try
        {
            await lab.StartAsync(cancellationToken);
            return lab;
        }
        catch
        {
            await lab.DisposeAsync();
            throw;
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>A store on its own connection with the queries the cases read.</summary>
    private sealed class ManagerDisplayLab : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private DbConnection? _connection;
        private Host? _db;
        private EfScimStore<Host>? _store;

        public ManagerDisplayLab(
            ScimTestDatabase database
        )
        {
            _database = database;
        }

        internal EfScimStore<Host> Store => _store ?? throw new InvalidOperationException("The lab is not started.");

        private IQueryable<ScimResourceRecord> SourceRecords => Db
            .Set<ScimResourceRecord>()
            .Where(row => row.TenantId == ScimManagerDisplayVersionStorageValues.Scope.TenantId
                && row.SourceId == ScimManagerDisplayVersionStorageValues.Scope.SourceId);

        private Host Db => _db ?? throw new InvalidOperationException("The lab is not started.");

        public async ValueTask DisposeAsync()
        {
            if (_db is not null)
            {
                await _db.DisposeAsync();
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }

            await _database.DisposeAsync();
        }

        internal async Task StartAsync(
            CancellationToken cancellationToken
        )
        {
            _connection = _database.CreateScimConnection();
            await _connection.OpenAsync(cancellationToken);
            _db = new Host(
                HostBuilder<Host>(_database, _connection)
                    .UseScimStore()
                    .Options);

            await _db.Database.EnsureCreatedAsync(cancellationToken);
            _store = new EfScimStore<Host>(_db, new ScimUserNamePreparation(), TimeProvider.System, []);
        }

        /// <summary>
        /// Creates the named manager and a blank one in the source and a named one in another source.
        /// </summary>
        internal async Task<string> CreateManagersAsync(
            CancellationToken cancellationToken
        )
        {
            var boss = await Store.CreateAsync(
                ScimManagerDisplayVersionStorageValues.Scope,
                ScimManagerDisplayVersionStorageValues.Type,
                Input("chief", ManagerName),
                cancellationToken);

            await Store.CreateAsync(
                ScimManagerDisplayVersionStorageValues.Scope,
                ScimManagerDisplayVersionStorageValues.Type,
                Input("blank", " "),
                cancellationToken);

            await Store.CreateAsync(
                ScimManagerDisplayVersionStorageValues.Other,
                ScimManagerDisplayVersionStorageValues.Type,
                Input("foreign", ManagerName),
                cancellationToken);

            return boss
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The arranged manager has no id.");
        }

        internal Task<string?> ReadSuffixAsync(
            string? id,
            CancellationToken cancellationToken
        ) => SourceRecords
            .Where(row => row.Id == id)
            .Select(row => row.ManagerDisplayJsonSuffix)
            .SingleAsync(cancellationToken);
    }
}
