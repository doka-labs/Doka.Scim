using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimServerGeneratedReplacementSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string TwoRoutes =
        """{"schemas":["urn:example:Asset"],"routes":[{"value":"west"},{"value":"east"}]}""";

    private const string MovedRoutesWithLabel = """
        {"schemas":["urn:example:Asset","urn:example:approval"],
         "routes":[{"value":"east"},{"value":"north"},{"value":"west"}],
         "urn:example:approval":{"label":"released"}}
        """;

    private const string MovedRoutesWithLabelPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"routes","value":[{"value":"east"},{"value":"north"},{"value":"west"}]},
         {"op":"add","path":"urn:example:approval:label","value":"released"}]}
        """;

    private const string MovedRoutes = """
        {"schemas":["urn:example:Asset"],"routes":[{"value":"east"},{"value":"north"},{"value":"west"}]}
        """;

    private const string MovedRoutesPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"routes","value":[{"value":"east"},{"value":"north"},{"value":"west"}]}]}
        """;

    protected ScimServerGeneratedReplacementSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_RequiredServerFields_AssignsTheRouteTypesWithoutTheUnsubmittedExtension(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, new RouteGenerator(), cancellationToken);

        // Act
        var created = await lab.CreateAsync(Shared.Asset, TwoRoutes, cancellationToken);

        // Assert
        Assert.Equal(
            "1/0",
            created
                .Resource
                .GetProperty("routes")[0]
                .GetProperty("type")
                .GetString());

        Assert.False(created.Resource.TryGetProperty(Shared.Extension, out _));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ModifyAsync_GeneratorOmitsARequiredField_Returns503AndKeepsTheStoredResource(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new RouteGenerator();
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, generator, cancellationToken);
        var created = await lab.CreateAsync(Shared.Asset, TwoRoutes, cancellationToken);
        var id = Id(created);
        generator.OmitIssuer = true;

        // Act
        var error = await Record.ExceptionAsync(() => lab.ModifyRequiredAsync(id, patch, cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var stored = await lab.ReadAsync(Shared.Asset, id, cancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(2, generator.Calls);
        Assert.Equal(1, await lab.CountJournalEntriesAsync(cancellationToken));
        Assert.Equal(created.Revision, stored.Revision);
        Assert.True(JsonElement.DeepEquals(created.Resource, stored.Resource));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ModifyAsync_NewRouteOwnersAndExtension_BindsTheGeneratedFieldsInTheWrite(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new RouteGenerator();
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, generator, cancellationToken);
        var created = await lab.CreateAsync(Shared.Asset, TwoRoutes, cancellationToken);
        var id = Id(created);

        // Act
        var changed = await lab.ModifyRequiredAsync(id, patch, cancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, changed.Revision);
        AssertNewState(changed.Resource);
        var stored = await lab.ReadAsync(Shared.Asset, id, cancellationToken);
        Assert.NotNull(stored);
        AssertNewState(stored.Resource);
        Assert.Equal(2, generator.Calls);
        Assert.Equal(2, await lab.CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ModifyAsync_RequiredFieldWriteRepeated_KeepsTheRevisionWithoutGeneratingAgain(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new RouteGenerator();
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, generator, cancellationToken);
        var created = await lab.CreateAsync(Shared.Asset, TwoRoutes, cancellationToken);
        var id = Id(created);
        var changed = await lab.ModifyRequiredAsync(id, patch, cancellationToken);
        RequireOutcome(created.Revision + 1, changed.Revision);

        // Act
        var repeated = await lab.ModifyRequiredAsync(id, patch, cancellationToken);

        // Assert
        Assert.Equal(changed.Revision, repeated.Revision);
        AssertNewState(repeated.Resource);
        Assert.Equal(2, generator.Calls);
        Assert.Equal(2, await lab.CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_OptionalServerFieldLeftOut_StoresTheSecondOwnerWithoutIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new RouteGenerator { LeaveSecondOwnerUnassignedOnCreate = true };
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, generator, cancellationToken);

        // Act
        var created = await lab.CreateAsync(Shared.OptionalAsset, TwoRoutes, cancellationToken);

        // Assert
        var routes = created.Resource.GetProperty("routes");
        Assert.Equal(
            "1/0",
            routes[0]
                .GetProperty("type")
                .GetString());

        Assert.False(
            routes[1]
                .TryGetProperty("type", out _));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ModifyAsync_NewListOwnerWithAnOptionalServerField_GeneratesItOnlyForTheNewOwner(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new RouteGenerator { LeaveSecondOwnerUnassignedOnCreate = true };
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, generator, cancellationToken);
        var created = await lab.CreateAsync(Shared.OptionalAsset, TwoRoutes, cancellationToken);
        var id = Id(created);

        // Act
        var changed = await lab.ModifyOptionalAsync(id, patch, cancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, changed.Revision);
        Assert.Equal(2, generator.Calls);
        var stored = await lab.ReadAsync(Shared.OptionalAsset, id, cancellationToken);
        Assert.NotNull(stored);
        var entries = stored
            .Resource
            .GetProperty("routes")
            .EnumerateArray()
            .ToDictionary(item => item
                    .GetProperty("value")
                    .GetString()
                ?? "");

        Assert.False(
            entries["east"]
                .TryGetProperty("type", out _));

        Assert.Equal(
            "1/0",
            entries["west"]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "2/1",
            entries["north"]
                .GetProperty("type")
                .GetString());

        Assert.Equal(2, await lab.CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ModifyAsync_OptionalFieldWriteRepeated_KeepsTheRevisionWithoutGeneratingAgain(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new RouteGenerator { LeaveSecondOwnerUnassignedOnCreate = true };
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, generator, cancellationToken);
        var created = await lab.CreateAsync(Shared.OptionalAsset, TwoRoutes, cancellationToken);
        var id = Id(created);
        var changed = await lab.ModifyOptionalAsync(id, patch, cancellationToken);
        RequireOutcome(created.Revision + 1, changed.Revision);

        // Act
        var repeated = await lab.ModifyOptionalAsync(id, patch, cancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, repeated.Revision);
        Assert.Equal(2, generator.Calls);
        Assert.Equal(2, await lab.CountJournalEntriesAsync(cancellationToken));
    }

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

    private static void AssertNewState(
        JsonElement state
    )
    {
        var routes = state.GetProperty("routes");
        Assert.Equal(
            "1/1",
            routes[0]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "2/1",
            routes[1]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "1/0",
            routes[2]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "issuer",
            state
                .GetProperty(Shared.Extension)
                .GetProperty("issuer")
                .GetString());
    }

    private async Task<GeneratedFieldLab> CreateLabAsync(
        int databaseLevel,
        int efLevel,
        RouteGenerator generator,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lab = new GeneratedFieldLab(database, generator);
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

    /// <summary>
    /// A store whose read-only fields come from a counting generator; each write runs in its own scope.
    /// </summary>
    private sealed class GeneratedFieldLab : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly RouteGenerator _generator;
        private DbConnection? _connection;
        private ServiceProvider? _root;

        public GeneratedFieldLab(
            ScimTestDatabase database,
            RouteGenerator generator
        )
        {
            _database = database;
            _generator = generator;
        }

        private ServiceProvider Root => _root ?? throw new InvalidOperationException("The lab is not started.");

        public async ValueTask DisposeAsync()
        {
            if (_root is not null)
            {
                await _root.DisposeAsync();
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
            var services = new ServiceCollection();
            var database = _database;
            var connection = _connection;
            services.AddDbContext<Host>(builder => database.UseHost(builder, connection));
            services.AddScimResourceStore<Host>();
            services.AddSingleton<IScimReadOnlyAttributeGenerator<Host>>(_generator);
            _root = services.BuildServiceProvider();
            await using var creation = Root.CreateAsyncScope();
            await creation
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        internal async Task<ScimResourceSnapshot> CreateAsync(
            ScimResourceTypeDefinition type,
            string body,
            CancellationToken cancellationToken
        )
        {
            await using var creation = Root.CreateAsyncScope();
            var store = creation.ServiceProvider.GetRequiredService<IScimResourceService>();

            return await store.CreateAsync(Shared.Scope, type, Parse(body, type), cancellationToken);
        }

        /// <summary>Moves the routes to new owners and adds the extension label, by replacement or by patch.</summary>
        internal Task<ScimResourceSnapshot> ModifyRequiredAsync(
            string id,
            bool patch,
            CancellationToken cancellationToken
        ) => ModifyAsync(Shared.Asset, id, patch, MovedRoutesWithLabel, MovedRoutesWithLabelPatch, cancellationToken);

        /// <summary>Moves the routes to new owners, by replacement or by patch.</summary>
        internal Task<ScimResourceSnapshot> ModifyOptionalAsync(
            string id,
            bool patch,
            CancellationToken cancellationToken
        ) => ModifyAsync(Shared.OptionalAsset, id, patch, MovedRoutes, MovedRoutesPatch, cancellationToken);

        internal async Task<ScimResourceSnapshot?> ReadAsync(
            ScimResourceTypeDefinition type,
            string id,
            CancellationToken cancellationToken
        )
        {
            await using var verify = Root.CreateAsyncScope();
            var reader = verify.ServiceProvider.GetRequiredService<IScimResourceService>();

            return await reader.GetAsync(Shared.Scope, type, id, cancellationToken);
        }

        internal async Task<int> CountJournalEntriesAsync(
            CancellationToken cancellationToken
        )
        {
            await using var verify = Root.CreateAsyncScope();

            return await verify
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken);
        }

        private async Task<ScimResourceSnapshot> ModifyAsync(
            ScimResourceTypeDefinition type,
            string id,
            bool patch,
            string replacement,
            string operations,
            CancellationToken cancellationToken
        )
        {
            await using var edit = Root.CreateAsyncScope();
            var store = edit.ServiceProvider.GetRequiredService<IScimResourceService>();
            if (!patch)
            {
                return await store.ReplaceAsync(
                    Shared.Scope,
                    type,
                    id,
                    Parse(replacement, type),
                    null,
                    cancellationToken);
            }

            using var document = JsonDocument.Parse(operations);

            return await store.PatchAsync(
                Shared.Scope,
                type,
                id,
                ScimPatchParser.ParseElement(document.RootElement, type),
                null,
                cancellationToken);
        }

        private static ScimResourceInput Parse(
            string body,
            ScimResourceTypeDefinition type
        ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), type);
    }

    private sealed class RouteGenerator : IScimReadOnlyAttributeGenerator<Host>
    {
        internal int Calls { get; private set; }
        internal bool OmitIssuer { get; set; }
        internal bool LeaveSecondOwnerUnassignedOnCreate { get; init; }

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
            var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var routes = submitted.GetProperty("routes");
            for (var index = 0; index < routes.GetArrayLength(); index++)
            {
                if (LeaveSecondOwnerUnassignedOnCreate
                    && Calls == 1
                    && index == 1)
                {
                    continue;
                }

                result.Add(
                    FormattableString.Invariant($"/routes/{index}/type"),
                    JsonSerializer.SerializeToElement(FormattableString.Invariant($"{Calls}/{index}")));
            }

            if (!OmitIssuer
                && submitted.TryGetProperty(Shared.Extension, out _))
            {
                result.Add("/" + Shared.Extension + "/issuer", JsonSerializer.SerializeToElement("issuer"));
            }

            return Task.FromResult<IReadOnlyDictionary<string, JsonElement>>(result);
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}

file static class Shared
{
    private const string Core = "urn:example:Asset";
    internal const string Extension = "urn:example:approval";

    internal static readonly ScimResourceTypeDefinition Asset = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            Core,
            "Asset",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition(
                            "type",
                            ScimAttributeType.Text,
                            required: true,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                    ]),
            ]),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Extension,
                    "Approval",
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "issuer",
                            ScimAttributeType.Text,
                            required: true,
                            mutability: ScimMutability.ReadOnly),
                    ]),
                false),
        ]);

    internal static readonly ScimResourceTypeDefinition OptionalAsset = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            Core,
            "Asset",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition(
                            "type",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                    ]),
            ]));

    internal static readonly ScimProvisioningScope Scope =
        new ScimProvisioningScope("tenant", "source", "client").WithWritePolicy((_, path)
            => path is not ("routes.type" or "issuer"));
}
