using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class
    ScimCustomAttributeConcurrentWriteSpecification<TServer> : ScimCustomAttributeSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    protected ScimCustomAttributeConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(false, ScimUniqueness.Server, 0, 1)]
    [DatabaseLines(true, ScimUniqueness.Server, 1, 0)]
    [DatabaseLines(false, ScimUniqueness.Global, 0, 1)]
    [DatabaseLines(true, ScimUniqueness.Global, 1, 0)]
    public async Task CreateAsync_TwoSessionsRaceForOneCustomClaim_CommitOneAndRollBackTheOther(
        int databaseLevel,
        int efLevel,
        bool sealedValues,
        ScimUniqueness mode,
        int privateRows,
        int plainRows
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var assets = await AssetRace.StartAsync(database, sealedValues, mode, cancellationToken);

        // Act
        var statuses = await assets.RaceForOneLabelAsync(1);

        // Assert
        Assert.Equal([201, 409], statuses);
        Assert.Equal(
            1,
            await assets
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await assets
                .Db
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await assets
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await assets
                .Db
                .Set<ScimAttributeClaim>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1 * privateRows,
            await assets
                .Db
                .Set<ScimPrivateAttributeRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1 * plainRows,
            await assets
                .Db
                .Set<ScimAttributeRecord>()
                .CountAsync(row => row.AttributePath == "label", cancellationToken));
    }

    [Theory]
    [DatabaseLines(false, ScimUniqueness.Server, 0, 1)]
    [DatabaseLines(true, ScimUniqueness.Server, 1, 0)]
    [DatabaseLines(false, ScimUniqueness.Global, 0, 1)]
    [DatabaseLines(true, ScimUniqueness.Global, 1, 0)]
    public async Task CreateAsync_RepeatedRacesForNewClaims_KeepExactlyOneResourcePerRace(
        int databaseLevel,
        int efLevel,
        bool sealedValues,
        ScimUniqueness mode,
        int privateRows,
        int plainRows
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var assets = await AssetRace.StartAsync(database, sealedValues, mode, cancellationToken);
        for (var wave = 1; wave <= 2; wave++)
        {
            var earlier = await assets.RaceForOneLabelAsync(wave);
            RequireSequence([201, 409], earlier);
        }

        // Act
        var statuses = await assets.RaceForOneLabelAsync(3);

        // Assert
        Assert.Equal([201, 409], statuses);
        Assert.Equal(
            3,
            await assets
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            3,
            await assets
                .Db
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            3,
            await assets
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            3,
            await assets
                .Db
                .Set<ScimAttributeClaim>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            3 * privateRows,
            await assets
                .Db
                .Set<ScimPrivateAttributeRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            3 * plainRows,
            await assets
                .Db
                .Set<ScimAttributeRecord>()
                .CountAsync(row => row.AttributePath == "label", cancellationToken));
    }

    [Theory]
    [DatabaseLines(false, ScimUniqueness.Server)]
    [DatabaseLines(true, ScimUniqueness.Server)]
    [DatabaseLines(false, ScimUniqueness.Global)]
    [DatabaseLines(true, ScimUniqueness.Global)]
    public async Task CreateAsync_DistinctClaimsWhoseSavesOverlap_CommitBothWhileRecoveryStaysReadable(
        int databaseLevel,
        int efLevel,
        bool sealedValues,
        ScimUniqueness mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var assets = await AssetRace.StartAsync(database, sealedValues, mode, cancellationToken);

        // WHY: The first write of an inventory takes its bootstrap lock, which would serialize the racing saves.
        await assets.RaceAsync([("existing", "tenant", "source")]);

        // Act
        var attempts = await assets.RaceDistinctLabelsWithOverlappingSavesAsync(12);

        // Assert
        Assert.All(attempts, attempt => Assert.Equal([201, 201], attempt.Statuses));
        Assert.All(attempts, attempt => Assert.Equal(0, attempt.RecoveryRows));
    }

    [Theory]
    [DatabaseLines(false, ScimUniqueness.Server, 3)]
    [DatabaseLines(true, ScimUniqueness.Server, 3)]
    [DatabaseLines(false, ScimUniqueness.Global, 1)]
    [DatabaseLines(true, ScimUniqueness.Global, 1)]
    public async Task CreateAsync_SharedLabelAcrossTenantsAndSources_CommitsAsTheUniquenessScopeAllows(
        int databaseLevel,
        int efLevel,
        bool sealedValues,
        ScimUniqueness mode,
        int created
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var assets = await AssetRace.StartAsync(database, sealedValues, mode, cancellationToken);
        (string Label, string Tenant, string Source)[] contenders =
        [
            ("shared", "tenant", "source"),
            ("SHARED", "tenant", "second"),
            ("Shared", "other", "source"),
        ];

        // Act
        var statuses = await assets.RaceAsync(contenders);

        // Assert
        Assert.Equal(created, statuses.Count(status => status == 201));
        Assert.Equal(contenders.Length - created, statuses.Count(status => status == 409));
        Assert.Equal(
            created,
            await assets
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            created,
            await assets
                .Db
                .Set<ScimAttributeClaim>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            created,
            await assets
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>Throws when an arranged step did not produce the expected values in order.</summary>
    private static void RequireSequence<T>(
        T[] expected,
        IEnumerable<T> actual
    )
    {
        if (!expected.SequenceEqual(actual))
        {
            throw new InvalidOperationException("The arranged step did not produce the expected values in order.");
        }
    }

    /// <summary>
    /// The Asset type whose label is unique within the server or globally, stored plainly or sealed as a private
    /// value, and the races of create requests in independent sessions against it.
    /// </summary>
    private sealed class AssetRace : IAsyncDisposable
    {
        private readonly ServiceProvider _app;
        private readonly CancellationToken _cancellationToken;
        private readonly ConcurrentSaves _overlap;
        private readonly ScimResourceTypeDefinition _type;
        private readonly AsyncServiceScope _view;

        private AssetRace(
            ServiceProvider app,
            ConcurrentSaves overlap,
            ScimResourceTypeDefinition type,
            CancellationToken cancellationToken
        )
        {
            _app = app;
            _overlap = overlap;
            _type = type;
            _cancellationToken = cancellationToken;
            _view = app.CreateAsyncScope();
            Db = _view.ServiceProvider.GetRequiredService<Host>();
        }

        internal Host Db { get; }

        public async ValueTask DisposeAsync()
        {
            await _view.DisposeAsync();
            await _app.DisposeAsync();
        }

        internal static async Task<AssetRace> StartAsync(
            ScimTestDatabase database,
            bool sealedValues,
            ScimUniqueness mode,
            CancellationToken cancellationToken
        )
        {
            var services = new ServiceCollection();
            var overlap = new ConcurrentSaves();
            services.AddDbContext<Host>(builder => database
                .UseHost(builder)
                .AddInterceptors(overlap));

            services.AddScimResourceStore<Host>("Demo_");
            if (sealedValues)
            {
                services.AddSingleton<IScimCustomAttributeProtection>(
                    new ScimCustomAttributeProtection(new ScimRetainedKeyRing()));

                services.AddSingleton<IScimPrivateUniquenessAuthority>(new Authority());
            }

            var type = new ScimResourceTypeDefinition(
                "Asset",
                "/Assets",
                new ScimSchemaDefinition(
                    "urn:example:Asset",
                    "Asset",
                    [
                        new ScimAttributeDefinition(
                            "label",
                            ScimAttributeType.Text,
                            uniqueness: mode,
                            returned: sealedValues
                                ? ScimReturned.Never
                                : ScimReturned.Default),
                    ]));

            var assets = new AssetRace(services.BuildServiceProvider(), overlap, type, cancellationToken);
            await assets.Db.Database.EnsureCreatedAsync(cancellationToken);

            return assets;
        }

        /// <summary>
        /// Races the labels "ALPHA-n" and "alpha-n" from one start and returns both statuses in order.
        /// </summary>
        internal async Task<int[]> RaceForOneLabelAsync(
            int wave
        )
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var one = CreateAsync($"ALPHA-{wave}", start.Task, "tenant", "source");
            var two = CreateAsync($"alpha-{wave}", start.Task, "tenant", "source");
            start.SetResult();
            var statuses = await Task.WhenAll(one, two);

            return statuses
                .Order()

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>
        /// Holds two creates of distinct labels until both saves are inside the store, reads the recovery state while
        /// they wait, and releases them; repeats for the given number of attempts.
        /// </summary>
        internal async Task<(int[] Statuses, int RecoveryRows)[]> RaceDistinctLabelsWithOverlappingSavesAsync(
            int attempts
        )
        {
            List<(int[] Statuses, int RecoveryRows)> results = [];
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                _overlap.Reset();
                var first = CreateAsync("first-distinct-" + attempt, Task.CompletedTask, "tenant", "source");
                var second = CreateAsync("second-distinct-" + attempt, Task.CompletedTask, "tenant", "source");
                int recoveryRows;
                try
                {
                    await _overlap.BothEntered.Task.WaitAsync(_cancellationToken);
                    var admin = new EfScimManagementRecovery<Host>(
                        _view.ServiceProvider.GetRequiredService<EfScimStore<Host>>(),
                        []);

                    var rows = await admin
                        .ReadAsync(
                            new ScimProvisioningScope("tenant", "source", "admin"),
                            Guid.NewGuid(),
                            _cancellationToken)
                        .WaitAsync(_cancellationToken);

                    recoveryRows = rows.Count;
                }
                finally
                {
                    _overlap.Release.TrySetResult();
                }

                results.Add((await Task.WhenAll(first, second), recoveryRows));
            }

            _overlap.Enabled = false;

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            return results.ToArray();
        }

        /// <summary>
        /// Races one create per contender from one start and returns the statuses in contender order.
        /// </summary>
        internal async Task<int[]> RaceAsync(
            (string Label, string Tenant, string Source)[] contenders
        )
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var competing = contenders
                .Select(item => CreateAsync(item.Label, start.Task, item.Tenant, item.Source))
                .ToArray();

            start.SetResult();

            return await Task.WhenAll(competing);
        }

        private async Task<int> CreateAsync(
            string label,
            Task start,
            string tenant,
            string source
        )
        {
            var scope = new ScimProvisioningScope(tenant, source, "client");
            var document = new JsonObject
            {
                ["schemas"] = new JsonArray(_type.BaseSchema.Id),
                ["label"] = label,
            };

            var input = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(document), _type);
            await start;

            return await ScimBusyRepetition.RunAsync(
                async () =>
                {
                    await using var request = _app.CreateAsyncScope();
                    var service = request.ServiceProvider.GetRequiredService<IScimResourceService>();
                    try
                    {
                        await service.CreateAsync(scope, _type, input, _cancellationToken);
                        return 201;
                    }
                    catch (ScimProtocolException exception) when (exception.ScimType == "uniqueness")
                    {
                        return exception.Status;
                    }
                },
                _cancellationToken);
        }
    }

    private sealed class ConcurrentSaves : SaveChangesInterceptor
    {
        private int _entered;
        internal bool Enabled { get; set; }

        internal TaskCompletionSource BothEntered { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Release { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Reset()
        {
            _entered = 0;
            Enabled = true;
            BothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled)
            {
                var entered = Interlocked.Increment(ref _entered);
                if (entered == 2)
                {
                    BothEntered.TrySetResult();
                }

                // WHY: Only the two saves that prove the overlap are held. A call repeated after a busy answer
                // saves alone, so it passes instead of waiting for a partner.
                if (entered <= 2)
                {
                    await Release.Task.WaitAsync(cancellationToken);
                }
            }

            return result;
        }
    }
}
