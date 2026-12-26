using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     One application with its accounts, its SCIM store and one integration variant. A run opens the application with
///     an account policy; a further run stands for a restart or for a second server.
/// </summary>
internal sealed class ScimAccountLab : IAsyncDisposable
{
    private readonly CancellationToken _cancellationToken;
    private readonly ScimTestDatabase _database;
    private readonly List<IAsyncDisposable> _runs = [];
    private readonly ScimAccountVariant _variant;

    private ScimAccountLab(
        ScimTestDatabase database,
        ScimAccountVariant variant,
        CancellationToken cancellationToken
    )
    {
        _database = database;
        _variant = variant;
        _cancellationToken = cancellationToken;
        Recipient = new ScimAccountRecipient();
    }

    internal ScimAccountLabHost Host { get; } = new();
    internal ScimAccountRecipient Recipient { get; }
    internal ScimAccountLabClock Clock { get; } = new();

    /// <summary>Gets a database interceptor that every later run uses.</summary>
    internal DbCommandInterceptor? Interceptor { get; set; }

    public async ValueTask DisposeAsync()
    {
        foreach (var run in _runs
            .AsEnumerable()
            .Reverse())
        {
            await run.DisposeAsync();
        }

        await _database.DisposeAsync();
    }

    internal static async Task<ScimAccountLab> StartAsync(
        IScimDatabaseServer server,
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant,
        CancellationToken cancellationToken
    )
    {
        var database = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lab = new ScimAccountLab(database, variant, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var db = lab.CreateContext(connection);
        await db.Database.EnsureCreatedAsync(cancellationToken);
        await lab.AddAccountAsync("main");

        return lab;
    }

    internal async Task AddAccountAsync(
        string key,
        bool active = true
    )
    {
        await EditAsync(db =>
        {
            db.Accounts.Add(
                new ScimLabAccount
                {
                    Key = key,
                    Administrative = active,
                    Effective = active,
                });

            return Task.CompletedTask;
        });

        Recipient.Accounts[key] = new ScimLabTargetAccount { Effective = active };
    }

    /// <summary>Opens a context without any account mapping, like a writer that does not know the projection.</summary>
    internal ScimAccountLabDb OpenContext()
    {
        var connection = _database.CreateScimConnection();
        connection.Open();
        var db = CreateContext(connection);
        _runs.Add(connection);
        _runs.Add(db);

        return db;
    }

    /// <summary>Changes the application tables like another writer of the application.</summary>
    internal async Task EditAsync(
        Func<ScimAccountLabDb, Task> edit
    )
    {
        await using var connection = _database.CreateScimConnection();
        await connection.OpenAsync(_cancellationToken);
        await using var db = CreateContext(connection);
        await edit(db);
        await db.SaveChangesAsync(_cancellationToken);
    }

    /// <summary>Waits until other work on the database waits for a lock or is done.</summary>
    internal async Task BlockedOrDoneAsync(
        Task work
    )
    {
        await using var connection = _database.CreateScimConnection();
        await connection.OpenAsync(_cancellationToken);
        await using var observer = CreateContext(connection);
        await ScimLockWait.BlockedOrDoneAsync(observer, work, _cancellationToken);
    }

    internal async Task<TResult> ReadAsync<TResult>(
        Func<ScimAccountLabDb, Task<TResult>> read
    )
    {
        await using var connection = _database.CreateScimConnection();
        await connection.OpenAsync(_cancellationToken);
        await using var db = CreateContext(connection);
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;

        return await read(db);
    }

    /// <summary>Reads the account as the application sees it after every confirmed effect.</summary>
    internal async Task<ScimLabState> StateAsync(
        string key = "main"
    )
    {
        if (_variant == ScimAccountVariant.Durable)
        {
            var target = Recipient.Accounts[key];

            return new ScimLabState(target.Effective, target.Marker, Joined(target.Rights));
        }

        return await ReadAsync(async db =>
        {
            var account = await db.Accounts.SingleAsync(row => row.Key == key, _cancellationToken);
            var rights = await db
                .Grants
                .Where(row => row.Account == key && !row.Local)
                .Select(row => row.Right)
                .ToListAsync(_cancellationToken);

            return new ScimLabState(account.Effective, account.Marker, Joined(rights));
        });
    }

    /// <summary>Reads the rights that the application granted by itself.</summary>
    internal Task<string> LocalRightsAsync(
        string key = "main"
    ) => ReadAsync(async db => Joined(
        await db
            .Grants
            .Where(row => row.Account == key && row.Local)
            .Select(row => row.Right)
            .ToListAsync(_cancellationToken)));

    /// <summary>Creates a group without any account mapping, so a policy can name its id.</summary>
    internal async Task<string> GroupAsync(
        ScimProvisioningScope scope,
        string name
    )
    {
        await using var connection = _database.CreateScimConnection();
        await connection.OpenAsync(_cancellationToken);
        await using var db = CreateContext(connection);
        var store = new EfScimStore<ScimAccountLabDb>(db, new ScimUserNamePreparation(), Clock, []);

        return (await store.CreateGroupAsync(scope, new ScimGroupCreate(name), _cancellationToken)).Id;
    }

    /// <summary>Opens the application with an account policy and an optional managed profile.</summary>
    internal async Task<ScimAccountLabRun> OpenAsync(
        ScimAccountPolicy policy,
        ScimManagedProfile<ScimLabAccount>? profile = null,
        Action<IServiceCollection>? configure = null
    )
    {
        var connection = _database.CreateScimConnection();
        await connection.OpenAsync(_cancellationToken);
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(Clock)
            .AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>()
            .AddSingleton(Host)
            .AddSingleton(Recipient)
            .AddScoped(_ => CreateContext(connection))
            .AddScoped<EfScimStore<ScimAccountLabDb>>();

        Register(services, policy);
        if (profile is not null)
        {
            Host.Profile = profile.Projection;
            services.AddScimManagedProfile<ScimAccountLabDb, ScimLabAccount>(profile);
        }

        configure?.Invoke(services);
        var run = new ScimAccountLabRun(
            services.BuildServiceProvider(
                new ServiceProviderOptions
                {
                    ValidateOnBuild = true,
                    ValidateScopes = true,
                }),
            connection,
            _cancellationToken);

        _runs.Add(run);

        return run;
    }

    private static string Joined(
        IEnumerable<string> rights
    ) => string.Join(' ', rights.Order(StringComparer.Ordinal));

    private void Register(
        IServiceCollection services,
        ScimAccountPolicy policy
    )
    {
        // WHY: The registration keeps the callback, so it binds the method of the database instead of this lab.
        Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = _database.UseHost;
        _ = _variant switch
        {
            ScimAccountVariant.SameContext => services.AddScimAccountProjection<ScimAccountLabDb, ScimAccountLabHost>(
                policy),
            ScimAccountVariant.SharedTransaction => services
                .AddScimSharedAccountProjection<ScimAccountLabDb, ScimAccountLabDb, ScimAccountLabHost>(
                    policy,
                    (_, connection, options) => useHost(options, connection)),
            _ => services.AddScimDurableAccountProjection<ScimAccountLabDb, ScimAccountLabHost, ScimAccountRecipient>(
                policy,
                "account-admin"),
        };
    }

    private ScimAccountLabDb CreateContext(
        DbConnection connection
    )
    {
        var builder = new DbContextOptionsBuilder<ScimAccountLabDb>();
        _database
            .UseHost(builder, connection)
            .UseScimStore("Al_");

        if (Interceptor is { } interceptor)
        {
            builder.AddInterceptors(interceptor);
        }

        return new ScimAccountLabDb(builder.Options);
    }
}

/// <summary>The visible state of an account: its access, its deletion marker and its provider rights.</summary>
internal sealed record ScimLabState(
    bool Effective,
    bool Marker,
    string Rights
);

/// <summary>A clock that stands still until a case moves it.</summary>
internal sealed class ScimAccountLabClock : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}
