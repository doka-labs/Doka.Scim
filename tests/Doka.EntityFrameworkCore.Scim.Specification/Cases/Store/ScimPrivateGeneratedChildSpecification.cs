using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPrivateGeneratedChildSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimPrivateGeneratedChildSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GeneratedStampOfTheWrongType_Throws503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new Generator(false),
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => store.Service.CreateAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            Body("original"),
            cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GeneratedStampOfTheWrongType_StoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new Generator(false),
            cancellationToken);

        // Act
        _ = await Record.ExceptionAsync(() => store.Service.CreateAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            Body("original"),
            cancellationToken));

        // Assert
        Assert.Equal(
            0,
            await store
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await store
                .Db
                .Set<ScimPrivateAttributeRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await store
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateAsync_PrivateOwner_NeverShowsTheClientCardToTheGenerator(
        int databaseLevel,
        int efLevel,
        bool valid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new Generator(valid);
        await using var store = await CreatePrivateStoreAsync(databaseLevel, efLevel, generator, cancellationToken);

        // Act
        _ = await Record.ExceptionAsync(() => store.Service.CreateAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            Body("original"),
            cancellationToken));

        // Assert
        Assert.Equal(1, generator.Calls);
        Assert.False(generator.SawPrivateValue);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_PrivateOwner_ReturnsTheResourceWithoutThePrivateCard(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new Generator(true),
            cancellationToken);

        // Act
        var created = await store.Service.CreateAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            Body("original"),
            cancellationToken);

        // Assert
        Assert.False(created.Resource.TryGetProperty("card", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_PrivateOwnerChanged_AdvancesTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new Generator(true),
            cancellationToken);

        var created = await store.Service.CreateAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            Body("original"),
            cancellationToken);

        // Act
        var replaced = await store.Service.ReplaceAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            ResourceId(created),
            Body("updated"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, replaced.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_SamePrivateOwnerAgain_KeepsTheRevisionWithoutGeneratingAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new Generator(true);
        await using var store = await CreatePrivateStoreAsync(databaseLevel, efLevel, generator, cancellationToken);
        var id = ResourceId(
            await store.Service.CreateAsync(
                ScimPrivateGeneratedChildValues.Shared.Scope,
                ScimPrivateGeneratedChildValues.Shared.Type,
                Body("original"),
                cancellationToken));

        var replaced = await store.Service.ReplaceAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            Body("updated"),
            null,
            cancellationToken);

        // Act
        var repeated = await store.Service.ReplaceAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            Body("updated"),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(replaced.Revision, repeated.Revision);
        Assert.Equal(1, generator.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ReplacedPrivateOwner_ReturnsTheResourceWithoutThePrivateCard(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new Generator(true),
            cancellationToken);

        var id = await CreateAndReplacePrivateOwnerAsync(store, cancellationToken);

        // Act
        var read = await store.Service.GetAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            cancellationToken);

        // Assert
        Assert.NotNull(read);
        Assert.False(read.Resource.TryGetProperty("card", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_PrivateOwner_KeepsTheAuthoritativeStampOnlyInTheEnvelope(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new Generator(true),
            cancellationToken);

        var id = ResourceId(
            await store.Service.CreateAsync(
                ScimPrivateGeneratedChildValues.Shared.Scope,
                ScimPrivateGeneratedChildValues.Shared.Type,
                Body("original"),
                cancellationToken));

        // Act
        await store.Service.ReplaceAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            Body("updated"),
            null,
            cancellationToken);

        // Assert
        using var plain = await ReadPrivateEnvelopeAsync(store, id, cancellationToken);
        var card = plain.RootElement.GetProperty("/card");
        Assert.Equal(
            "updated",
            card
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            "authority-only",
            card
                .GetProperty("stamp")
                .GetString());

        Assert.False(
            await store
                .Db
                .Set<ScimAttributeRecord>()
                .AnyAsync(row => row.TextValue == "authority-only", cancellationToken));

        Assert.False(
            await store
                .Db
                .Set<ScimJournalEntry>()
                .AnyAsync(
                    row => row.ReleasedValues != null && row.ReleasedValues.Contains("authority-only"),
                    cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_PrivateOwnerRemoved_DeletesTheEnvelopeWithoutGenerating(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new Generator(true);
        await using var store = await CreatePrivateStoreAsync(databaseLevel, efLevel, generator, cancellationToken);
        var id = await CreateAndReplacePrivateOwnerAsync(store, cancellationToken);
        var current = await store.Service.GetAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            cancellationToken);

        if (current is null)
        {
            throw new InvalidOperationException("The arranged value current is missing.");
        }

        var empty = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new { schemas = new[] { ScimPrivateGeneratedChildValues.Shared.Schema } }),
            ScimPrivateGeneratedChildValues.Shared.Type);

        // Act
        var removed = await store.Service.ReplaceAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            empty,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(current.Revision + 1, removed.Revision);
        Assert.Empty(
            await store
                .Db
                .Set<ScimPrivateAttributeRecord>()
                .AsNoTracking()
                .ToListAsync(cancellationToken));

        Assert.Equal(1, generator.Calls);
    }

    private static ScimResourceInput Body(
        string label
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimPrivateGeneratedChildValues.Shared.Schema },
                card = new
                {
                    label,
                    stamp = "client-forged",
                },
            }),
        ScimPrivateGeneratedChildValues.Shared.Type);

    private static string ResourceId(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? string.Empty;

    private static async Task<JsonDocument> ReadPrivateEnvelopeAsync(
        PrivateStore store,
        string id,
        CancellationToken cancellationToken
    )
    {
        var envelope = await store
            .Db
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        return JsonDocument.Parse(
            store.Protector.Unprotect(
                new ScimCustomAttributeBinding("tenant", "feed", id, ScimPrivateGeneratedChildValues.Shared.Schema),
                envelope.Envelope));
    }

    /// <summary>
    /// Creates the private owner with the label "original", replaces it twice with "updated", and returns its id.
    /// </summary>
    private static async Task<string> CreateAndReplacePrivateOwnerAsync(
        PrivateStore store,
        CancellationToken cancellationToken
    )
    {
        var id = ResourceId(
            await store.Service.CreateAsync(
                ScimPrivateGeneratedChildValues.Shared.Scope,
                ScimPrivateGeneratedChildValues.Shared.Type,
                Body("original"),
                cancellationToken));

        await store.Service.ReplaceAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            Body("updated"),
            null,
            cancellationToken);

        await store.Service.ReplaceAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.Shared.Type,
            id,
            Body("updated"),
            null,
            cancellationToken);

        return id;
    }

    /// <summary>
    /// Creates the database, an open SCIM connection and a store whose read-only attributes come from the generator and
    /// whose private attributes go through an in-memory envelope.
    /// </summary>
    private async Task<PrivateStore> CreatePrivateStoreAsync(
        int databaseLevel,
        int efLevel,
        IScimReadOnlyAttributeGenerator<Host> generator,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: The options callback below is kept by the service registration; it binds the method of the database
        // instead of capturing the variable that the store disposes.
        Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
        var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        var services = new ServiceCollection();
        services.AddDbContext<Host>(config => useHost(config, connection));
        services.AddScimResourceStore<Host>();
        var protector = new TestEnvelope();
        services.AddSingleton(generator);
        services.AddSingleton<IScimCustomAttributeProtection>(protector);
        var root = services.BuildServiceProvider();
        var scope = root.CreateAsyncScope();
        var store = new PrivateStore(database, connection, root, scope, protector);
        await store.Db.Database.EnsureCreatedAsync(cancellationToken);

        return store;
    }

    /// <summary>
    /// Database, connection, provider and scope of one private-attribute store, disposed in reverse order.
    /// </summary>
    private sealed class PrivateStore : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _root;
        private readonly AsyncServiceScope _scope;

        internal PrivateStore(
            ScimTestDatabase database,
            DbConnection connection,
            ServiceProvider root,
            AsyncServiceScope scope,
            TestEnvelope protector
        )
        {
            _database = database;
            _connection = connection;
            _root = root;
            _scope = scope;
            Protector = protector;
        }

        internal TestEnvelope Protector { get; }

        internal Host Db => _scope.ServiceProvider.GetRequiredService<Host>();

        internal IScimResourceService Service => _scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _root.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>Generator double that stamps the card and records whether the client card ever reached it.</summary>
    private sealed class Generator : IScimReadOnlyAttributeGenerator<Host>
    {
        private readonly bool _valid;

        public Generator(
            bool valid
        )
        {
            _valid = valid;
        }

        public int Calls { get; private set; }

        public bool SawPrivateValue { get; private set; }

        public Task<IReadOnlyDictionary<string, JsonElement>> GenerateAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            JsonElement submitted,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            SawPrivateValue |= submitted.TryGetProperty("card", out _);

            return Task.FromResult<IReadOnlyDictionary<string, JsonElement>>(
                new Dictionary<string, JsonElement>
                {
                    ["/card/stamp"] = _valid
                        ? JsonSerializer.SerializeToElement("authority-only")
                        : JsonSerializer.SerializeToElement(47),
                });
        }
    }

    private sealed class TestEnvelope : IScimCustomAttributeProtection
    {
        private readonly Dictionary<(ScimCustomAttributeBinding, Guid), byte[]> _values = [];

        public byte[] Protect(
            ScimCustomAttributeBinding binding,
            byte[] plaintext
        )
        {
            var id = Guid.NewGuid();

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            _values.Add((binding, id), plaintext.ToArray());

            return id.ToByteArray();
        }

        public byte[] Unprotect(
            ScimCustomAttributeBinding binding,
            byte[] ciphertext
        ) => _values[(binding, new Guid(ciphertext))]

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
