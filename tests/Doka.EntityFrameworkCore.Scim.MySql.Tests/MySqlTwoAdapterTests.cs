namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>One host that keeps one inventory on the MySQL adapter and another one on the SQLite adapter.</summary>
public sealed class MySqlTwoAdapterTests
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "client");

    private readonly MySqlServer _server;

    public MySqlTwoAdapterTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task CreateUserAsync_ContextsOnTwoAdaptersInOneHost_KeepsEachUserInItsStore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateAsync(0, 0, cancellationToken);
        await using var file = new SqliteConnection("Data Source=:memory:");
        await file.OpenAsync(cancellationToken);
        var services = new ServiceCollection();
        AddContexts(services, database, file);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var server = scope.ServiceProvider.GetRequiredService<ServerContext>();
        var local = scope.ServiceProvider.GetRequiredService<FileContext>();
        await CreateTablesAsync(server, cancellationToken);
        await CreateTablesAsync(local, cancellationToken);

        // Act
        await CreateAsync(server, "server-user", cancellationToken);
        await CreateAsync(local, "file-user", cancellationToken);

        // Assert
        Assert.Equal("server-user", await ReadNameAsync(server, cancellationToken));
        Assert.Equal("file-user", await ReadNameAsync(local, cancellationToken));
    }

    private static Task CreateTablesAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => db
        .GetService<IRelationalDatabaseCreator>()
        .CreateTablesAsync(cancellationToken);

    /// <summary>Registers one context on the server and one on the file database.</summary>
    private static void AddContexts(
        IServiceCollection services,
        ScimTestDatabase database,
        SqliteConnection file
    )
    {
        // WHY: EF Core throws once a process caches twenty internal service providers, and no other test of this
        // project uses these two configurations again.
        services.AddDbContext<ServerContext>(options => database
            .UseHost(options)
            .UseScimStore("Two_")
            .EnableServiceProviderCaching(false));

        services.AddDbContext<FileContext>(options => options
            .UseScimSqliteConnection(file, "Two_")
            .EnableServiceProviderCaching(false));
    }

    private static Task<ScimStoredResource> CreateAsync<TContext>(
        TContext db,
        string userName,
        CancellationToken cancellationToken
    )
        where TContext : DbContext
        => new EfScimStore<TContext>(db, new ScimUserNamePreparation(), TimeProvider.System, []).CreateUserAsync(
            s_scope,
            new ScimUserCreate(userName),
            cancellationToken);

    private static Task<string> ReadNameAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => db
        .Set<ScimUser>()
        .AsNoTracking()
        .Select(row => row.UserName)
        .SingleAsync(cancellationToken);

    private sealed class ServerContext : DbContext
    {
        public ServerContext(
            DbContextOptions<ServerContext> options
        ) : base(options) { }
    }

    private sealed class FileContext : DbContext
    {
        public FileContext(
            DbContextOptions<FileContext> options
        ) : base(options) { }
    }
}
