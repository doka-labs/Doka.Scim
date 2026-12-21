namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimResourceServiceSpecification<TServer>
{
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimResourceInput Input(
        string json
    ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), ScimResourceServiceValues.Shared.Type);

    private static EfScimStore<Host> CreateStore(
        Host context
    ) => new(context, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static string Id(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The arranged resource has no id.");

    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The arranged step returned {actual} instead of {expected}."));
        }
    }

    private static async Task RequireFailureAsync(
        Func<Task> step
    )
    {
        if (await Record.ExceptionAsync(step) is not ScimProtocolException)
        {
            throw new InvalidOperationException("The arranged step did not fail with a protocol error.");
        }
    }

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

    /// <summary>Opens a lab on a new database whose store uses the default table names.</summary>
    private Task<ServiceLab> CreateLabAsync(
        int databaseLevel,
        int efLevel
    ) => CreateLabAsync(databaseLevel, efLevel, builder => builder.UseScimStore());

    /// <summary>Opens a lab on a new database whose context options the caller completes.</summary>
    private async Task<ServiceLab> CreateLabAsync(
        int databaseLevel,
        int efLevel,
        Func<DbContextOptionsBuilder<Host>, DbContextOptionsBuilder<Host>> configure
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var lab = new ServiceLab(database);
        try
        {
            await lab.StartAsync(configure, TestCancellationToken);
            return lab;
        }
        catch
        {
            await lab.DisposeAsync();
            throw;
        }
    }

    private sealed class ResourceClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddYears(55);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>A created database with one open connection, one long-lived context and its stores.</summary>
    private sealed class ServiceLab : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private DbConnection? _connection;
        private Host? _db;
        private DbContextOptions<Host>? _options;

        public ServiceLab(
            ScimTestDatabase database
        )
        {
            _database = database;
        }

        internal ScimTestDatabase Database => _database;

        /// <summary>The long-lived context of the lab.</summary>
        internal Host Db => _db ?? throw new InvalidOperationException("The lab is not started.");

        /// <summary>A store on the long-lived context with the system clock.</summary>
        internal EfScimStore<Host> Store => CreateStore(Db);

        internal ResourceClock Clock { get; } = new();

        /// <summary>A store on the long-lived context with the settable clock.</summary>
        internal EfScimStore<Host> ClockStore => new(Db, new ScimUserNamePreparation(), Clock, []);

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

        /// <summary>Creates another context on the same connection; the caller disposes it.</summary>
        internal Host NewContext() => new(_options ?? throw new InvalidOperationException("The lab is not started."));

        internal async Task StartAsync(
            Func<DbContextOptionsBuilder<Host>, DbContextOptionsBuilder<Host>> configure,
            CancellationToken cancellationToken
        )
        {
            _connection = _database.CreateScimConnection();
            await _connection.OpenAsync(cancellationToken);
            _options = configure(HostBuilder<Host>(_database, _connection))
                .Options;

            _db = new Host(_options);
            await _db.Database.EnsureCreatedAsync(cancellationToken);
        }
    }
}
