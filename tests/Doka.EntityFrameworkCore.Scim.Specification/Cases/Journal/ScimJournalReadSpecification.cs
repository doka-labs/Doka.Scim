namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalReadSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimJournalReadSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task ReadAsync_FirstHistoryPage_ReturnsTheFirstThreeRevisionsAndMore(
        int databaseLevel,
        int efLevel,
        bool values,
        bool links
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, values, links);

        // Act
        var page = await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.True(page.HasMore);
        Assert.Equal([1L, 2L, 3L], page.Entries.Select(row => row.Revision));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task ReadAsync_FirstHistoryPage_ListsOnlyReadablePathsWithoutPathOnlyValues(
        int databaseLevel,
        int efLevel,
        bool values,
        bool links
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, values, links);

        // Act
        var page = await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.All(
            page.Entries,
            row =>
            {
                Assert.DoesNotContain("userName", row.ChangedPaths);
                Assert.Contains("locale", row.ChangedPaths);
                Assert.False(row.Values.ContainsKey("locale"));
            });
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_MappingsGranted_LinksEveryRevisionToItsDeliveryEvidence(
        int databaseLevel,
        int efLevel,
        bool values
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, values, true);

        // Act
        var page = await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.All(
            page.Entries,
            row =>
            {
                var link = Assert.Single(row.Mappings);
                Assert.Equal(
                    (history.Mappings[row.Revision], "accounts", "profile"),
                    (link.EvidenceId, link.Target, link.Mapping));
            });
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_MappingsNotGranted_ReturnsNoMappings(
        int databaseLevel,
        int efLevel,
        bool values
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, values, false);

        // Act
        var page = await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.All(page.Entries, row => Assert.Empty(row.Mappings));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_ValuesGranted_ReturnsOnlyTheChangedReadableValues(
        int databaseLevel,
        int efLevel,
        bool links
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, true, links);

        // Act
        var page = await history.ReadAsync(0, TestCancellationToken);

        // Assert
        var first = Assert.Single(page.Entries[0].Values);
        Assert.Equal(("displayName", "first"), (first.Key, Text(first.Value.After)));
        Assert.Empty(page.Entries[1].Values);
        var third = Assert.Single(page.Entries[2].Values);
        Assert.Equal(("first", "third"), (Text(third.Value.Before), Text(third.Value.After)));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_ValuesNotGranted_ReturnsNoValues(
        int databaseLevel,
        int efLevel,
        bool links
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, false, links);

        // Act
        var page = await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.All(page.Entries, row => Assert.Empty(row.Values));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_LastHistoryPageWithValuesAndMappingsGranted_ReturnsOnlyTheFinalRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, true, true);

        // Act
        var last = await history.ReadAsync(3, TestCancellationToken);

        // Assert
        Assert.False(last.HasMore);
        var final = Assert.Single(last.Entries);
        Assert.Equal("fourth", Text(final.Values["displayName"].After));
        Assert.Equal(
            history.Mappings[4],
            Assert.Single(final.Mappings)
                .EvidenceId);
    }

    private static string? Text(
        JsonElement? value
    ) => value?.GetString();

    /// <summary>
    /// A user written four times with a delivery mapping, a journal whose policy may grant the values and the
    /// mappings of the history, and an interceptor that records the journal reads.
    /// </summary>
    private sealed class JournalHistory : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _session;
        private string? _id;

        private JournalHistory(
            ScimTestDatabase database,
            bool values,
            bool links
        )
        {
            _database = database;
            Policy = new AuditPolicy
            {
                Values = values,
                Mappings = links,
            };

            var services = new ServiceCollection();
            services.AddSingleton<ScimJournalPolicy>(Policy);
            services.AddSingleton(
                new ScimDeliveryProfile(
                    "tenant",
                    "idp",
                    "accounts",
                    "profile",
                    1,
                    Type,
                    [new ScimFilterPath(null, "displayName", null)]));

            services.AddDbContext<JournalContext>(options => database
                .UseHost(options)
                .AddInterceptors(Capture));

            services.AddScimResourceStore<JournalContext>("Proof_");
            services.AddScoped<IScimResourceMapping<JournalContext>, ScimDeliveryMapping<JournalContext>>();
            _provider = services.BuildServiceProvider();
            _session = _provider.CreateAsyncScope();
        }

        private static ScimResourceTypeDefinition Type => ScimIdentityResourceTypes.User;

        private AuditPolicy Policy { get; }

        internal JournalReads Capture { get; } = new();

        /// <summary>Gets the delivery message id of every resource revision.</summary>
        internal Dictionary<long, string> Mappings { get; private set; } = [];

        public async ValueTask DisposeAsync()
        {
            await _session.DisposeAsync();
            await _provider.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<JournalHistory> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool values,
            bool links
        )
        {
            var history = new JournalHistory(
                await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken),
                values,
                links);

            await history.WriteAsync(TestCancellationToken);

            return history;
        }

        /// <summary>
        /// Reads three history entries from the given offset while the interceptor records the reads.
        /// </summary>
        internal async Task<ScimJournalPage> ReadAsync(
            int offset,
            CancellationToken cancellationToken
        )
        {
            var id = _id ?? throw new InvalidOperationException("The user was not written.");
            Capture.Start();
            var page = await _session
                .ServiceProvider
                .GetRequiredService<IScimJournal>()
                .ReadAsync(
                    ScimJournalReadValues.JournalHistory.Scope,
                    Type.Name,
                    id,
                    offset,
                    3,
                    null,
                    null,
                    cancellationToken);

            Capture.Stop();

            return page;
        }

        internal string Quote(
            string identifier
        ) => _database.QuoteIdentifier(identifier);

        private static ScimResourceInput Input(
            string name,
            string locale
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { Type.BaseSchema.Id },
                    userName = "staff",
                    displayName = name,
                    locale,
                }),
            Type);

        /// <summary>Creates the user and replaces it three times; the second write changes only the locale.</summary>
        private async Task WriteAsync(
            CancellationToken cancellationToken
        )
        {
            var db = _session.ServiceProvider.GetRequiredService<JournalContext>();
            await db.Database.EnsureCreatedAsync(cancellationToken);
            var store = _session.ServiceProvider.GetRequiredService<EfScimStore<JournalContext>>();
            var resource = await store.CreateAsync(
                ScimJournalReadValues.JournalHistory.Scope,
                Type,
                Input("first", "en-GB"),
                cancellationToken);

            var id = resource
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The user has no id.");

            await store.ReplaceAsync(
                ScimJournalReadValues.JournalHistory.Scope,
                Type,
                id,
                Input("first", "de-DE"),
                null,
                cancellationToken);

            await store.ReplaceAsync(
                ScimJournalReadValues.JournalHistory.Scope,
                Type,
                id,
                Input("third", "fr-FR"),
                null,
                cancellationToken);

            await store.ReplaceAsync(
                ScimJournalReadValues.JournalHistory.Scope,
                Type,
                id,
                Input("fourth", "it-IT"),
                null,
                cancellationToken);

            Mappings = await db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .ToDictionaryAsync(
                    row => row.ResourceRevision ?? throw new InvalidOperationException("A message has no revision."),
                    row => row.Id,
                    cancellationToken);

            _id = id;
        }
    }

    private sealed class JournalContext : DbContext
    {
        public JournalContext(
            DbContextOptions<JournalContext> options
        ) : base(options) { }
    }

    private sealed class AuditPolicy : ScimJournalPolicy
    {
        internal bool Values { get; init; }
        internal bool Mappings { get; init; }

        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => scope.ActorId == "auditor" && permission == ScimJournalAction.ReadHistory;

        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => path is "displayName" or "locale" or "userName";

        public override bool ReadPath(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => path is "displayName" or "locale";

        public override bool ReadValue(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => Values && path is "displayName" or "userName";

        public override bool ReadMappings(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId
        ) => Mappings;
    }

    /// <summary>Records the SQL and the row count of every journal query between start and stop.</summary>
    private sealed class JournalReads : DbCommandInterceptor
    {
        private bool _recording;

        internal List<JournalRead> Reads { get; } = [];

        internal void Start()
        {
            Reads.Clear();
            _recording = true;
        }

        internal void Stop() => _recording = false;

        /// <summary>Selects the recorded reads whose SQL names the given quoted column.</summary>
        internal JournalRead[] Naming(
            string quotedColumn
        ) => Reads
            .Where(read => read.Sql.Contains(quotedColumn, StringComparison.Ordinal))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        public override InterceptionResult DataReaderDisposing(
            DbCommand command,
            DataReaderDisposingEventData eventData,
            InterceptionResult result
        )
        {
            if (_recording && command.CommandText.Contains("Journal", StringComparison.Ordinal))
            {
                Reads.Add(new JournalRead(command.CommandText, eventData.ReadCount - 1));
            }

            return result;
        }
    }

    /// <summary>One journal query and the number of rows it returned.</summary>
    private sealed record JournalRead(
        string Sql,
        int Rows
    );
}
