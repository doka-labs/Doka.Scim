using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Recovery;

/// <summary>
/// The asynchronous store on MySQL and MariaDB reads large protected requests only where a caller needs them: a
/// keyset read transfers one request, positions and windows transfer none, and expired sensitive copies are left out.
/// The transferred bytes are read from the session status of the server.
/// </summary>
public sealed class MySqlAsyncRetentionTests
{
    private static readonly DateTimeOffset s_now = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    private static readonly string s_userCollection = ScimAsyncIntent.CollectionKeyFor(ScimIdentityResourceTypes.User);

    private readonly MySqlServer _server;

    public MySqlAsyncRetentionTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task ReadPendingWindowAsync_PageOf32LargeRequests_TransfersEachRequestOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scan = await AsyncStore.StartAsync(_server, "async_scan", "Scan_", cancellationToken);
        await scan.AcceptPendingAsync(32);
        var start = await scan.SentBytesAsync();

        // Act
        var page = await scan.Store.ReadPendingWindowAsync(32, ScimAsyncStates.Any, null, null, cancellationToken);

        // Assert
        var sent = await scan.SentBytesAsync() - start;
        Assert.Equal(32, page.Count);
        Assert.InRange(sent, scan.Payload.Length * 32L, scan.Payload.Length * 32L + 64 * 1024);
    }

    [Fact]
    public async Task ReadPendingWindowAsync_AfterAKeysetPosition_TransfersOnlyTheNextRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scan = await AsyncStore.StartAsync(_server, "async_scan", "Scan_", cancellationToken);
        await scan.AcceptPendingAsync(32);
        var page = await scan.Store.ReadPendingWindowAsync(32, ScimAsyncStates.Any, null, null, cancellationToken);
        var cursor = new ScimAsyncPosition(page[0].Accepted, page[0].Intent.TransactionId);
        var start = await scan.SentBytesAsync();

        // Act
        var next = await scan.Store.ReadPendingWindowAsync(1, ScimAsyncStates.Any, cursor, null, cancellationToken);

        // Assert
        var sent = await scan.SentBytesAsync() - start;
        var item = Assert.Single(next);
        Assert.Equal(page[1].Intent.TransactionId, item.Intent.TransactionId);
        Assert.Equal(scan.Payload, item.Intent.ProtectedRequest);
        Assert.InRange(sent, scan.Payload.Length, scan.Payload.Length + 16 * 1024);
    }

    [Fact]
    public async Task FindPendingEndAsync_PendingRequests_ReturnsTheLastPositionWithoutTransferringRequests()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scan = await AsyncStore.StartAsync(_server, "async_scan", "Scan_", cancellationToken);
        await scan.AcceptPendingAsync(32);
        var page = await scan.Store.ReadPendingWindowAsync(32, ScimAsyncStates.Any, null, null, cancellationToken);
        var start = await scan.SentBytesAsync();

        // Act
        var end = await scan.Store.FindPendingEndAsync(ScimAsyncStates.Any, cancellationToken);

        // Assert
        var sent = await scan.SentBytesAsync() - start;
        Assert.Equal(new ScimAsyncPosition(page[^1].Accepted, page[^1].Intent.TransactionId), end);
        Assert.InRange(sent, 1, 16 * 1024);
    }

    [Fact]
    public async Task ReadPendingWindowAsync_EmptyWindowAtTheEnd_ReturnsNothingWithoutTransferringRequests()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scan = await AsyncStore.StartAsync(_server, "async_scan", "Scan_", cancellationToken);
        await scan.AcceptPendingAsync(32);
        if (await scan.Store.FindPendingEndAsync(ScimAsyncStates.Any, cancellationToken) is not { } end)
        {
            throw new InvalidOperationException("The arranged value is no ScimAsyncPosition.");
        }

        await scan.AcceptLaterAsync();
        var start = await scan.SentBytesAsync();

        // Act
        var window = await scan.Store.ReadPendingWindowAsync(1, ScimAsyncStates.Any, end, end, cancellationToken);

        // Assert
        var sent = await scan.SentBytesAsync() - start;
        Assert.Empty(window);
        Assert.InRange(sent, 1, 16 * 1024);
    }

    [Fact]
    public async Task ReadPendingWindowAsync_AfterTheEndPosition_ReturnsTheRequestAcceptedLater()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scan = await AsyncStore.StartAsync(_server, "async_scan", "Scan_", cancellationToken);
        await scan.AcceptPendingAsync(32);
        if (await scan.Store.FindPendingEndAsync(ScimAsyncStates.Any, cancellationToken) is not { } end)
        {
            throw new InvalidOperationException("The arranged value is no ScimAsyncPosition.");
        }

        var laterId = await scan.AcceptLaterAsync();

        // Act
        var next = await scan.Store.ReadPendingWindowAsync(1, ScimAsyncStates.Any, end, null, cancellationToken);

        // Assert
        Assert.Equal(
            laterId,
            Assert.Single(next)
                .Intent.TransactionId);
    }

    [Fact]
    public async Task FindAsync_ExpiredSensitiveCopy_ReturnsTheRequestWithoutTheCopy()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var retention = await AsyncStore.StartAsync(
            _server,
            "async_retention",
            "Retention_",
            cancellationToken);

        var expired = await retention.AcceptSensitiveAsync([1], s_now.AddMinutes(-1));
        var start = await retention.SentBytesAsync();

        // Act
        var record = await retention.Store.FindAsync(expired.TransactionId, s_scope, cancellationToken);

        // Assert
        var sent = await retention.SentBytesAsync() - start;
        Assert.NotNull(record);
        Assert.Null(record.Intent.ProtectedSensitiveBody);
        Assert.InRange(sent, 1, 64 * 1024);
    }

    [Fact]
    public async Task ReadPendingWindowAsync_ExpiredSensitiveCopy_ScansTheRequestWithoutTheCopy()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var retention = await AsyncStore.StartAsync(
            _server,
            "async_retention",
            "Retention_",
            cancellationToken);

        var expired = await retention.AcceptSensitiveAsync([1], s_now.AddMinutes(-1));
        var start = await retention.SentBytesAsync();

        // Act
        var pending = await retention.Store.ReadPendingWindowAsync(
            32,
            ScimAsyncStates.Any,
            null,
            null,
            cancellationToken);

        // Assert
        var sent = await retention.SentBytesAsync() - start;
        Assert.Null(
            Assert.Single(pending, row => row.Intent.TransactionId == expired.TransactionId)
                .Intent.ProtectedSensitiveBody);

        Assert.InRange(sent, 1, 64 * 1024);
    }

    [Fact]
    public async Task FindAsync_ActiveSensitiveCopy_ReturnsTheRequestAndTheCopyForExecution()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var retention = await AsyncStore.StartAsync(
            _server,
            "async_retention",
            "Retention_",
            cancellationToken);

        var active = await retention.AcceptSensitiveAsync(
            RandomNumberGenerator.GetBytes(1024 * 1024),
            s_now.AddHours(1));

        var start = await retention.SentBytesAsync();

        // Act
        var execution = await retention.Store.FindAsync(active.TransactionId, s_scope, cancellationToken);

        // Assert
        var sent = await retention.SentBytesAsync() - start;
        var record = Assert.IsType<ScimAsyncRecord>(execution);
        Assert.Equal(active.ProtectedRequest, record.Intent.ProtectedRequest);
        Assert.Equal(active.ProtectedSensitiveBody, record.Intent.ProtectedSensitiveBody);
        Assert.True(sent >= 2 * 1024 * 1024);
    }

    [Fact]
    public async Task FindResultAsync_ActiveRequest_ReturnsOnlyItsSubjectWithoutTheRequestOrTheCopy()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var retention = await AsyncStore.StartAsync(
            _server,
            "async_retention",
            "Retention_",
            cancellationToken);

        var active = await retention.AcceptSensitiveAsync(
            RandomNumberGenerator.GetBytes(1024 * 1024),
            s_now.AddHours(1));

        var start = await retention.SentBytesAsync();

        // Act
        var found = await retention.Store.FindResultAsync(active.TransactionId, s_scope, cancellationToken);

        // Assert
        var sent = await retention.SentBytesAsync() - start;
        var result = Assert.IsType<ScimAsyncRecord>(found);
        Assert.Empty(result.Intent.ProtectedRequest);
        Assert.Null(result.Intent.ProtectedSensitiveBody);
        Assert.Null(result.Completed);
        Assert.Equal(active.SubjectId, result.Intent.SubjectId);
        Assert.InRange(sent, 1, 64 * 1024);
    }

    /// <summary>
    /// A database of its own with the asynchronous store on a clock only the case moves and an open connection,
    /// whose session status reports the bytes the server sent.
    /// </summary>
    private sealed class AsyncStore : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly FixedClock _clock;
        private readonly MySqlDatabase _container;
        private readonly AsyncServiceScope _lifetime;
        private readonly ServiceProvider _provider;

        private AsyncStore(
            MySqlDatabase container,
            FixedClock clock,
            ServiceProvider provider,
            CancellationToken cancellationToken
        )
        {
            _container = container;
            _clock = clock;
            _provider = provider;
            _cancellationToken = cancellationToken;
            _lifetime = provider.CreateAsyncScope();
            Db = _lifetime.ServiceProvider.GetRequiredService<Host>();
            Store = _lifetime.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        }

        private Host Db { get; }

        internal IScimAsyncStore Store { get; }

        internal byte[] Payload { get; } = RandomNumberGenerator.GetBytes(256 * 1024);

        public async ValueTask DisposeAsync()
        {
            await _lifetime.DisposeAsync();
            await _provider.DisposeAsync();
            await _container.DisposeAsync();
        }

        internal static async Task<AsyncStore> StartAsync(
            MySqlServer server,
            string name,
            string prefix,
            CancellationToken cancellationToken
        )
        {
            var container = server.CreateDatabase(name);
            await container.StartAsync(cancellationToken);
            var services = new ServiceCollection();
            var clock = new FixedClock();
            services.AddSingleton<TimeProvider>(clock);
            services.AddDbContext<Host>(options => options.UseMySql(
                container.GetConnectionString(),
                server.Version,
                mysql => mysql.UseScim()));

            services.AddScimResourceStore<Host>(prefix);
            var store = new AsyncStore(container, clock, services.BuildServiceProvider(), cancellationToken);
            await store.Db.Database.OpenConnectionAsync(cancellationToken);
            await store
                .Db
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(cancellationToken);

            return store;
        }

        internal async Task AcceptPendingAsync(
            int count
        )
        {
            for (var index = 0; index < count; index++)
            {
                await Store.AcceptAsync(
                    new ScimAsyncIntent(NewId(), s_scope, "User", "PATCH", "subject", Payload)
                    {
                        CollectionKey = s_userCollection,
                    },
                    _cancellationToken);
            }
        }

        internal async Task<string> AcceptLaterAsync()
        {
            // WHY: Requests accepted at the same instant are ordered by their random transaction id; a later request
            // needs a later instant.
            _clock.Now = s_now.AddTicks(1);
            var laterId = NewId();
            await Store.AcceptAsync(
                new ScimAsyncIntent(laterId, s_scope, "User", "PATCH", "later", Payload)
                {
                    CollectionKey = s_userCollection,
                },
                _cancellationToken);

            return laterId;
        }

        /// <summary>Accepts the request with a sensitive copy of 1 MiB that expires at the given instant.</summary>
        internal async Task<ScimAsyncIntent> AcceptSensitiveAsync(
            byte[] request,
            DateTimeOffset expires
        )
        {
            var intent = new ScimAsyncIntent(
                NewId(),
                s_scope,
                "User",
                "PATCH",
                "sensitive",
                request,
                RandomNumberGenerator.GetBytes(1024 * 1024),
                expires) { CollectionKey = s_userCollection };

            await Store.AcceptAsync(intent, _cancellationToken);

            return intent;
        }

        internal async Task<long> SentBytesAsync()
        {
            await using var command = Db
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = "SHOW SESSION STATUS LIKE 'Bytes_sent'";
            await using var reader = await command.ExecuteReaderAsync(_cancellationToken);

            return await reader.ReadAsync(_cancellationToken)
                ? long.Parse(reader.GetString(1), CultureInfo.InvariantCulture)
                : throw new InvalidOperationException("The server reported no sent bytes.");
        }

        private static string NewId() => Guid
            .NewGuid()
            .ToString("N");
    }

    private sealed class FixedClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = s_now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
