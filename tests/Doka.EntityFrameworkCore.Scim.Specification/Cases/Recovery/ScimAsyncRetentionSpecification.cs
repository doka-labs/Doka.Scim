using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Retention of the sensitive request copies of asynchronous operations: validation on acceptance, order of tied
/// receipts, and purging of expired copies.
/// </summary>
public abstract partial class ScimAsyncRetentionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Valid = "valid";
    private const string Expired = "expired";
    private const string BatchDirectory = "0e5f7a9b1c3d4e5f6a7b8c9d0e1f2a3b";

    protected ScimAsyncRetentionSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_SensitiveCopyWithoutAnExpiry_ThrowsArgumentException(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var error = await Record.ExceptionAsync(() => store.AcceptAsync(
            ScimAsyncRetentionValues.Missing,
            cancellationToken));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_RejectedSensitiveCopy_StoresNoOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        _ = await Record.ExceptionAsync(() => store.AcceptAsync(ScimAsyncRetentionValues.Missing, cancellationToken));

        // Assert
        Assert.Null(
            await store.FindAsync(
                ScimAsyncRetentionValues.Missing.TransactionId,
                ScimAsyncRetentionValues.Scope,
                cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptBatchAsync_ChildWithoutAnExpiry_ThrowsArgumentException(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var error = await Record.ExceptionAsync(() => store.AcceptBatchAsync(MixedBatch(), cancellationToken));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptBatchAsync_RejectedBatch_StoresNoChild(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        _ = await Record.ExceptionAsync(() => store.AcceptBatchAsync(MixedBatch(), cancellationToken));

        // Assert
        Assert.Empty(await store.DirectoryAsync(BatchDirectory, ScimAsyncRetentionValues.Scope, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadPendingWindowAsync_PagesOfOneWithTiedReceipts_ReturnsTheOperationsInIdOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);

        // Act
        var pages = await lab.PageOneByOneAsync();

        // Assert
        Assert.Equal(
            lab.TiedIds,
            pages
                .Select(page => page.Intent.TransactionId)
                .ToArray());

        Assert.All(pages, page => Assert.Equal(DateTimeOffset.UnixEpoch, page.Accepted));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadPendingWindowAsync_UnexpiredSensitiveCopy_ReturnsTheCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);

        // Act
        var pending = await lab.Store.ReadPendingWindowAsync(32, ScimAsyncStates.Any, null, null, cancellationToken);

        // Assert
        Assert.Equal(
            lab.Intents[Valid].ProtectedSensitiveBody,
            pending.Single(record => record.Intent.TransactionId == lab.Intents[Valid].TransactionId)
                .Intent.ProtectedSensitiveBody);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadPendingWindowAsync_ExpiredSensitiveCopy_ReturnsNoCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);

        // Act
        var pending = await lab.Store.ReadPendingWindowAsync(32, ScimAsyncStates.Any, null, null, cancellationToken);

        // Assert
        Assert.Null(
            pending.Single(record => record.Intent.TransactionId == lab.Intents[Expired].TransactionId)
                .Intent.ProtectedSensitiveBody);
    }

    [Theory]
    [DatabaseLines]
    public async Task FindAsync_UnexpiredSensitiveCopy_ReturnsTheCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);

        // Act
        var found = await lab.Store.FindAsync(
            lab.Intents[Valid].TransactionId,
            ScimAsyncRetentionValues.Scope,
            cancellationToken);

        // Assert
        Assert.Equal(lab.Intents[Valid].ProtectedSensitiveBody, found?.Intent.ProtectedSensitiveBody);
    }

    [Theory]
    [DatabaseLines]
    public async Task FindAsync_ExpiredSensitiveCopy_ReturnsNoCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);

        // Act
        var found = await lab.Store.FindAsync(
            lab.Intents[Expired].TransactionId,
            ScimAsyncRetentionValues.Scope,
            cancellationToken);

        // Assert
        Assert.NotNull(found);
        Assert.Null(found.Intent.ProtectedSensitiveBody);
    }

    [Theory]
    [DatabaseLines(0, 1)]
    [DatabaseLines(1, 0)]
    public async Task PurgeSensitiveAsync_BatchOfOne_PurgesOneDiscardableCopyPerCall(
        int databaseLevel,
        int efLevel,
        int earlierPurges,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);
        for (var purge = 0; purge < earlierPurges; purge++)
        {
            await lab.Store.PurgeSensitiveAsync(1, cancellationToken);
        }

        // Act
        var purged = await lab.Store.PurgeSensitiveAsync(1, cancellationToken);

        // Assert
        Assert.Equal(expected, purged);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeSensitiveAsync_EveryDiscardableCopy_KeepsOnlyTheUnexpiredCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);

        // Act
        await lab.Store.PurgeSensitiveAsync(10, cancellationToken);

        // Assert
        Assert.Equal(1, await lab.CountSensitiveBodiesAsync());
        Assert.Equal(
            lab.Intents[Valid].ProtectedSensitiveBody,
            (await lab.Store.FindAsync(
                lab.Intents[Valid].TransactionId,
                ScimAsyncRetentionValues.Scope,
                cancellationToken))?.Intent.ProtectedSensitiveBody);

        Assert.Null(
            (await lab.Store.FindAsync(
                lab.Intents[Expired].TransactionId,
                ScimAsyncRetentionValues.Scope,
                cancellationToken))?.Intent.ProtectedSensitiveBody);
    }

    private static ScimAsyncIntent[] MixedBatch()
    {
        var valid = ScimAsyncRetentionValues.Missing with
        {
            SensitiveBodyExpires = new DateTimeOffset(
                2100,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero),
        };

        return [Child(valid, 0), Child(ScimAsyncRetentionValues.Missing, 1)];
    }

    private static ScimAsyncIntent Child(
        ScimAsyncIntent intent,
        int index
    ) => intent with
    {
        TransactionId = ScimSecurityEvents.BulkTransaction(BatchDirectory, index),
        BatchSlot = new ScimAsyncBatchSlot(
            BatchDirectory,
            index,
            index,
            "https://scim.example/results/" + BatchDirectory),
    };

    /// <summary>
    /// A valid copy that expires in 2100 and an expired copy, both accepted at the same receipt time.
    /// </summary>
    private sealed class RetentionLab : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _scope;

        private RetentionLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _scope = host.CreateScope();
            Store = _scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();
            var valid = ScimAsyncRetentionValues.Missing with
            {
                TransactionId = "1a1a1a1a1a1a4a1a8a1a1a1a1a1a1a1a",
                SensitiveBodyExpires = new DateTimeOffset(
                    2100,
                    1,
                    1,
                    0,
                    0,
                    0,
                    TimeSpan.Zero),
            };

            Intents = new Dictionary<string, ScimAsyncIntent>(StringComparer.Ordinal)
            {
                [Valid] = valid,
                [Expired] = valid with
                {
                    TransactionId = "3c3c3c3c3c3c4c3c8c3c3c3c3c3c3c3c",
                    SensitiveBodyExpires = new DateTimeOffset(
                        2000,
                        1,
                        1,
                        0,
                        0,
                        0,
                        TimeSpan.Zero),
                },
            };

            TiedIds = Intents
                .Values
                .Select(intent => intent.TransactionId)
                .Order(StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        internal IScimAsyncStore Store { get; }

        internal Dictionary<string, ScimAsyncIntent> Intents { get; }

        internal string[] TiedIds { get; }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<RetentionLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
            var lab = new RetentionLab(host, cancellationToken);
            await lab.AcceptAndTieAsync();

            return lab;
        }

        /// <summary>Reads the pending operations one page of one record at a time.</summary>
        internal async Task<List<ScimAsyncRecord>> PageOneByOneAsync()
        {
            List<ScimAsyncRecord> pages = [];
            ScimAsyncPosition? position = null;
            foreach (var _ in TiedIds)
            {
                var next = (await Store.ReadPendingWindowAsync(
                    1,
                    ScimAsyncStates.Any,
                    position,
                    null,
                    _cancellationToken)).Single();

                pages.Add(next);
                position = new ScimAsyncPosition(next.Accepted, next.Intent.TransactionId);
            }

            return pages;
        }

        internal Task<int> CountSensitiveBodiesAsync() => Operations()
            .CountAsync(row => EF.Property<byte[]?>(row, "SensitiveBody") != null, _cancellationToken);

        private DbSet<ScimAsyncOperation> Operations() => _scope
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimAsyncOperation>();

        /// <summary>Accepts the intents and ties every receipt.</summary>
        private async Task AcceptAndTieAsync()
        {
            foreach (var intent in Intents.Values)
            {
                await Store.AcceptAsync(intent, _cancellationToken);
            }

            var tiedIds = TiedIds;
            var tied = await Operations()
                .Where(row => tiedIds.Contains(EF.Property<string>(row, "TransactionId")))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        row => EF.Property<long>(row, "Accepted"),
                        DateTimeOffset.UnixEpoch.UtcTicks),
                    _cancellationToken);

            if (tied != TiedIds.Length)
            {
                throw new InvalidOperationException("The retention rows could not be prepared.");
            }
        }
    }
}
