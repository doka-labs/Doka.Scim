namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimDigestFunctionTests
{
    // WHY: Two queries across a closed and reopened host connection are one sequence; the contract is that the store
    // installs the deterministic digest function again for every new connection lifetime.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SqlQuery_DigestAcrossHostConnectionLifetimes_TranslatesAndReinstallsTheDeterministicFunction(
        bool openBeforeContext
    )
    {
        // Arrange
        const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        if (openBeforeContext)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder()
            .UseSqlite(connection, provider => provider.UseScim())
            .UseScimStore()
            .Options;

        List<(string Sql, string Value, long Flags)> lifetimes = [];

        // Act
        for (var iteration = 0; iteration < 2; iteration++)
        {
            await using var db = new DbContext(options);
            var input = db.Database.SqlQuery<string>($"SELECT 'abc' AS Value");
            var matched = input.Where(value => ScimRelationalHash.Sha256Ascii(value) == expected);
            var value = await matched.SingleAsync(cancellationToken);
            var deterministic = db.Database.SqlQuery<long>(
                $"SELECT flags AS Value FROM pragma_function_list WHERE name = 'doka_scim_sha256_ascii'");

            lifetimes.Add((matched.ToQueryString(), value, await deterministic.SingleAsync(cancellationToken)));
            await connection.CloseAsync();
            if (openBeforeContext)
            {
                await connection.OpenAsync(cancellationToken);
            }
        }

        // Assert
        Assert.Equal(2, lifetimes.Count);
        Assert.All(
            lifetimes,
            lifetime =>
            {
                Assert.Contains("doka_scim_sha256_ascii(", lifetime.Sql, StringComparison.Ordinal);
                Assert.Equal("abc", lifetime.Value);
                Assert.True((lifetime.Flags & 2048L) != 0, $"Expected the deterministic flag, found {lifetime.Flags}.");
            });
    }

    [Fact]
    public async Task SqlQuery_DigestInTwoContextsOnOneOpenConnection_FindsTheFunctionInBoth()
    {
        // Arrange
        const string digest = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder()
            .UseSqlite(connection, provider => provider.UseScim())
            .UseScimStore()
            .Options;

        await using var first = new DbContext(options);
        await using var second = new DbContext(options);
        List<bool> matched = [];

        // Act
        foreach (var db in (DbContext[])[first, second, first])
        {
            matched.Add(
                await db
                    .Database
                    .SqlQuery<string>($"SELECT 'abc' AS Value")
                    .Where(value => ScimRelationalHash.Sha256Ascii(value) == digest)
                    .AnyAsync(cancellationToken));
        }

        // Assert
        Assert.Equal([true, true, true], matched);
    }

    [Fact]
    public async Task SqlQuery_DigestOnAReusedPooledConnection_FindsTheFunction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var file = await PooledFile.CreateAsync(cancellationToken);
        await file.MatchesDigestAsync(cancellationToken);

        // Act
        var matched = await file.MatchesDigestAsync(cancellationToken);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public async Task SqlQuery_DigestInAWorkerScope_FindsTheFunction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var file = await PooledFile.CreateAsync(cancellationToken);
        await file.MatchesDigestAsync(cancellationToken);

        // Act
        // WHY: Both workers hold a connection at once, so at least one of them gets a connection the pool opens new.
        var matched = await MatchInWorkersAsync(file, 2, cancellationToken);

        // Assert
        Assert.All(matched, Assert.True);
    }

    [Fact]
    public async Task SqlQuery_DigestAfterThePoolsWereCleared_FindsTheFunction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var file = await PooledFile.CreateAsync(cancellationToken);
        await file.MatchesDigestAsync(cancellationToken);
        file.ClearPool();

        // Act
        var matched = await file.MatchesDigestAsync(cancellationToken);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public async Task SqlQuery_DigestOnATypedBuilderWithAHostConnection_FindsTheFunction()
    {
        // Arrange
        const string digest = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var builder = new DbContextOptionsBuilder<DbContext>();
        var configured = builder.UseScimSqliteConnection(connection);
        await using var db = new DbContext(configured.Options);

        // Act
        var matched = await db
            .Database
            .SqlQuery<string>($"SELECT 'abc' AS Value")
            .Where(value => ScimRelationalHash.Sha256Ascii(value) == digest)
            .AnyAsync(cancellationToken);

        // Assert
        Assert.Same(builder, configured);
        Assert.Same(connection, db.Database.GetDbConnection());
        Assert.True(matched);
    }

    [Fact]
    public void CommandInitialized_CommandWithoutASqliteConnection_ReturnsItUnchanged()
    {
        // Arrange
        using var command = new SqliteCommand("SELECT 1");

        // Act
        var result = new SqliteScimDigestFunction().CommandInitialized(null!, command);

        // Assert
        Assert.Same(command, result);
        Assert.Null(result.Connection);
    }

    /// <summary>Compares the digest in several thread pool workers at once.</summary>
    private static Task<bool[]> MatchInWorkersAsync(
        PooledFile file,
        int workers,
        CancellationToken cancellationToken
    ) => Task.WhenAll(
        Enumerable
            .Range(0, workers)
            .Select(_ => Task.Run(() => file.MatchesDigestAsync(cancellationToken), cancellationToken))
            .ToArray());

    /// <summary>A file database whose contexts take their connections from the pool of the driver.</summary>
    private sealed class PooledFile : IAsyncDisposable
    {
        private const string Digest = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

        private readonly string _connection;
        private readonly DirectoryInfo _directory;
        private readonly ServiceProvider _services;

        private PooledFile()
        {
            _directory = Directory.CreateTempSubdirectory("doka-scim-pool-");
            _connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(_directory.FullName, "store.db"),
                Pooling = true,
            }.ConnectionString;

            var services = new ServiceCollection();
            services.AddDbContext<DbContext>(options => options.UseScimSqlite(_connection));
            _services = services.BuildServiceProvider();
        }

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            ClearPool();
            _directory.Delete(true);
        }

        internal static async Task<PooledFile> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var file = new PooledFile();
            await using var scope = file._services.CreateAsyncScope();
            await scope
                .ServiceProvider
                .GetRequiredService<DbContext>()
                .Database
                .EnsureCreatedAsync(cancellationToken);

            return file;
        }

        internal void ClearPool()
        {
            using var connection = new SqliteConnection(_connection);
            SqliteConnection.ClearPool(connection);
        }

        /// <summary>Compares a digest in the database in a scope of its own.</summary>
        internal async Task<bool> MatchesDigestAsync(
            CancellationToken cancellationToken
        )
        {
            await using var scope = _services.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<DbContext>()
                .Database
                .SqlQuery<string>($"SELECT 'abc' AS Value")
                .Where(value => ScimRelationalHash.Sha256Ascii(value) == Digest)
                .AnyAsync(cancellationToken);
        }
    }
}
