using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>What a resource mapping and a delivery message learn about one write.</summary>
public abstract class ScimResourceChangeSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Before = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"one","title":"old","nickName":"nick"}
        """;

    private const string After = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"one","title":"new"}
        """;

    private const string Patch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"title","value":"new"},{"op":"remove","path":"nickName"}]}
        """;

    protected ScimResourceChangeSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Scope => new("tenant", "hr", "writer");
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(false, "replace")]
    [DatabaseLines(true, "patch")]
    public async Task StageAsync_ChangedUser_NamesTheChangeItsRevisionsAndItsJournalEntry(
        int databaseLevel,
        int efLevel,
        bool patch,
        string operation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var db = await OpenAsync(database);
        var mapping = new Recorder("only", []);
        var store = Store(db, mapping);
        var id = await CreateAsync(store);

        // Act
        await ChangeAsync(store, id, patch);

        // Assert
        var change = mapping.Changes[^1];
        var entry = await db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(row => row.Revision == 2, TestCancellationToken);

        Assert.Equal((operation, 1L, 2L), (change.Operation, change.PreviousRevision, change.Revision));
        Assert.Equal((entry.OperationId, id), (change.OperationId, change.ResourceId));
        Assert.Equal(entry.ChangedUtcTicks, change.Changed.UtcTicks);
        Assert.Equal(["nickName", "title"], change.ChangedAttributes.Order(StringComparer.Ordinal));
        Assert.Equal(
            "old",
            change
                .Before
                ?.Resource
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            "new",
            change
                .After
                ?.Resource
                .GetProperty("title")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task StageAsync_CreatedUser_HasNoPrecedingState(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var db = await OpenAsync(database);
        var mapping = new Recorder("only", []);

        // Act
        await CreateAsync(Store(db, mapping));

        // Assert
        var change = Assert.Single(mapping.Changes);
        Assert.Equal(("create", null, 1L), (change.Operation, change.PreviousRevision, change.Revision));
        Assert.Null(change.Before);
        Assert.NotNull(change.After);
    }

    [Theory]
    [DatabaseLines]
    public async Task StageAsync_DeletedUser_HasNoFollowingState(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var db = await OpenAsync(database);
        var mapping = new Recorder("only", []);
        var store = Store(db, mapping);
        var id = await CreateAsync(store);

        // Act
        await store.DeleteAsync(Scope, ScimIdentityResourceTypes.User, id, null, TestCancellationToken);

        // Assert
        var change = mapping.Changes[^1];
        Assert.Equal(("delete", 1L), (change.Operation, change.PreviousRevision));
        Assert.NotNull(change.Before);
        Assert.Null(change.After);
    }

    [Theory]
    [DatabaseLines]
    public async Task StageAsync_SameTransitionByReplaceAndPatch_GivesEqualChangesAndDeliveries(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var db = await OpenAsync(database);
        var mapping = new Recorder("only", []);
        var store = Store(db, mapping);
        var replaced = await CreateAsync(store);
        var patched = await CreateAsync(store, "two");

        // Act
        await ChangeAsync(store, replaced, false);
        await ChangeAsync(store, patched, true, "two");

        // Assert
        var (first, second) = (mapping.Changes[^2], mapping.Changes[^1]);
        Assert.Equal(first.ChangedAttributes, second.ChangedAttributes);
        Assert.Equal(Values(first.After), Values(second.After));
        var messages = await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .Where(row => row.ResourceRevision == 2)
            .ToListAsync(TestCancellationToken);

        Assert.Equal(2, messages.Count);
        Assert.Equal(messages[0].Payload, messages[1].Payload);
        Assert.Equal(messages[0].ChangedFields, messages[1].ChangedFields);
        var entries = await db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Where(row => row.Revision == 2)
            .Select(row => row.ChangedAttributes)
            .ToListAsync(TestCancellationToken);

        Assert.Equal(entries[0], entries[1]);
    }

    [Theory]
    [DatabaseLines(false, "replace")]
    [DatabaseLines(true, "patch")]
    public async Task StageAsync_ReleasedFieldChanged_StoresTheChangeWithTheDelivery(
        int databaseLevel,
        int efLevel,
        bool patch,
        string operation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var db = await OpenAsync(database);
        var store = Store(db);
        var id = await CreateAsync(store);

        // Act
        await ChangeAsync(store, id, patch);

        // Assert
        var message = (await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(row => row.ResourceRevision == 2, TestCancellationToken)).Operation();

        Assert.Equal((operation, 1L, 3L), (message.Change, message.PreviousRevision, message.Generation));
        Assert.Equal(ScimIdentitySchemas.User.Id + ":title", message.ChangedFields);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_TwoMappings_RunInRegistrationOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var db = await OpenAsync(database);
        List<string> calls = [];
        var store = Store(db, new Recorder("second", calls), new Recorder("first", calls));

        // Act
        await CreateAsync(store);

        // Assert
        Assert.Equal(["second", "first"], calls);
    }

    private static string Values(
        ScimResourceSnapshot? snapshot
    )
    {
        var resource = snapshot?.Resource ?? throw new InvalidOperationException("The change has no later state.");

        return string.Join(
            ';',
            resource
                .EnumerateObject()
                .Where(property => property.Name is not ("id" or "meta" or "userName"))
                .Select(property => property.Name + "=" + property.Value.GetRawText())
                .Order(StringComparer.Ordinal));
    }

    private static async Task<string> CreateAsync(
        EfScimStore<DbContext> store,
        string name = "one"
    ) => (await store.CreateAsync(Scope, ScimIdentityResourceTypes.User, Input(Before, name), TestCancellationToken))
        .Resource
        .GetProperty("id")
        .GetRequiredString();

    private static Task<ScimResourceSnapshot> ChangeAsync(
        EfScimStore<DbContext> store,
        string id,
        bool patch,
        string name = "one"
    ) => patch
        ? store.PatchAsync(
            Scope,
            ScimIdentityResourceTypes.User,
            id,
            ScimPatchParser.Parse(Encoding.UTF8.GetBytes(Patch), ScimIdentityResourceTypes.User),
            null,
            TestCancellationToken)
        : store.ReplaceAsync(
            Scope,
            ScimIdentityResourceTypes.User,
            id,
            Input(After, name),
            null,
            TestCancellationToken);

    private static ScimResourceInput Input(
        string body,
        string name
    ) => ScimResourceInputValidator.Parse(
        Encoding.UTF8.GetBytes(body.Replace("\"one\"", $"\"{name}\"", StringComparison.Ordinal)),
        ScimIdentityResourceTypes.User);

    private static EfScimStore<DbContext> Store(
        DbContext db,
        params IScimResourceMapping<DbContext>[] mappings
    ) => new(
        db,
        new ScimUserNamePreparation(),
        TimeProvider.System,
        [],
        [
            .. mappings,
            new ScimDeliveryMapping<DbContext>(
                new ScimDeliveryProfile(
                    "tenant",
                    "hr",
                    "app",
                    "profile",
                    3,
                    ScimIdentityResourceTypes.User,
                    [new ScimFilterPath(null, "title", null), new ScimFilterPath(null, "displayName", null)])),
        ]);

    private static async Task<DbContext> OpenAsync(
        ScimTestDatabase database
    )
    {
        var builder = new DbContextOptionsBuilder();
        database.UseHost(builder);
        var db = new DbContext(
            builder.UseScimStore("Change_")
                .Options);

        await db.Database.EnsureCreatedAsync(TestCancellationToken);

        return db;
    }

    /// <summary>Keeps the changes it receives and notes its name in a shared call list.</summary>
    private sealed class Recorder : IScimResourceMapping<DbContext>
    {
        private readonly List<string> _calls;
        private readonly string _name;

        internal Recorder(
            string name,
            List<string> calls
        )
        {
            _name = name;
            _calls = calls;
        }

        internal List<ScimResourceChange> Changes { get; } = [];

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            _calls.Add(_name);
            Changes.Add(change);

            return Task.CompletedTask;
        }
    }
}
