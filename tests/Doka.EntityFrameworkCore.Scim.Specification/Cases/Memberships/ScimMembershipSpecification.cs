using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimMembershipSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Scope => new(
        "tenant",
        "feed",
        "actor",
        serviceBase: new Uri("https://scim.example/scim/v2"));

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_EntraRemovalFromAnImmutableList_RollsBackTheEarlierRename(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var schema = ScimMembershipValues.Group.BaseSchema;
        var fields = schema.Attributes.Select(field => field.Name == "members"
            ? new ScimAttributeDefinition(
                field.Name,
                field.Type,
                multiValued: true,
                mutability: ScimMutability.Immutable,
                subAttributes: field.SubAttributes)
            : field);

        var group = new ScimResourceTypeDefinition(
            "Group",
            "/Groups",
            new ScimSchemaDefinition(schema.Id, "Group", fields));

        var scope = new ScimProvisioningScope(
            "tenant",
            "feed",
            "actor",
            referenceTypes: [ScimMembershipValues.User, group]);

        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var member = await CreateAsync(
            store,
            ScimMembershipValues.User,
            new JsonObject { ["userName"] = "subject" },
            scope);

        var id = await CreateAsync(store, group, Body("original", member), scope);
        var before = await store.GetAsync(scope, group, id, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged group is missing.");

        var journals = await db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken);

        var patch = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new object[]
                {
                    new
                    {
                        op = "Replace",
                        path = "displayName",
                        value = "changed",
                    },
                    new
                    {
                        op = "Remove",
                        path = "members",
                        value = new[] { new { value = member } },
                    },
                },
            });

        var operations = ScimPatchParser.Parse(patch, group, ScimCompatibilityProfile.Entra);

        // Act
        var error = await Record.ExceptionAsync(() => store.PatchAsync(
            scope,
            group,
            id,
            operations,
            null,
            TestCancellationToken));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (failure.Status, failure.ScimType));
        await using var reader = Context(database, connection);
        var after = await CreateStore(reader)
            .GetAsync(scope, group, id, TestCancellationToken);

        Assert.NotNull(after);
        Assert.Equal(before.Revision, after.Revision);
        Assert.True(JsonElement.DeepEquals(before.Resource, after.Resource));
        Assert.Equal(
            journals,
            await reader
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            1,
            await reader
                .Set<ScimGroupAffiliationRecord>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_CachedMemberTargetReAddedWithTheWrongType_ReturnsInvalidValueWithoutAChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("team"));
        var before = await db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken);

        var packet = $$"""
            {"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[
              {"op":"add","path":"members","value":[{"value":"{{user}}","type":"User"}]},
              {"op":"remove","path":"members"},
              {"op":"add","path":"members","value":[{"value":"{{user}}","type":"Group"}]}]}
            """;

        // Act
        var error = await Record.ExceptionAsync(() => store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            ScimPatchParser.Parse(Encoding.UTF8.GetBytes(packet), ScimMembershipValues.Group),
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.False(
            await db
                .Set<ScimGroupMemberRecord>()
                .AnyAsync(TestCancellationToken));

        Assert.Equal(
            before,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_TwoMembersSwapped_TracksOnlyTheChangedEdges(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var setup = Context(database, connection);
        var store = CreateStore(setup);
        var first = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "first" });
        var second = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "second" });
        var third = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "third" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("team", first, second, third));
        await using var writer = Context(database, connection);
        List<string?> tracked = [];
        writer.ChangeTracker.Tracked += (_, args) =>
        {
            if (args.Entry.Entity is ScimGroupMemberRecord edge)
            {
                tracked.Add(edge.Value);
            }
        };

        // Act
        await ReplaceAsync(CreateStore(writer), group, Body("team", second, first, third));

        // Assert
        Assert.Equal(2, tracked.Count);
        Assert.Contains(first, tracked);
        Assert.Contains(second, tracked);
        var values = await writer
            .Set<ScimGroupMemberRecord>()
            .AsNoTracking()
            .OrderBy(row => row.Position)
            .Select(row => row.Value)
            .ToArrayAsync(TestCancellationToken);

        Assert.Equal(new[] { second, first, third }, values);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ExistingMembersReordered_KeepTheirSearchKeysAndImmutableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var first = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "first" });
        var second = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "second" });
        var group = Body("team", first, second);
        foreach (var member in Assert
            .IsType<JsonNode>(group["members"], exactMatch: false)
            .AsArray())
        {
            Assert
                .IsType<JsonNode>(member, exactMatch: false)["type"] = "User";

            member["display"] = "label-" + (string?)member["value"];
            member["$ref"] = "Users/" + (string?)member["value"];
        }

        var id = await CreateAsync(store, ScimMembershipValues.Group, group);
        var keys = db
            .Set<ScimGroupMemberRecord>()
            .AsNoTracking()
            .OrderBy(row => row.Position)
            .Select(row => new
            {
                row.Value,
                row.TypeMatch,
                row.TypeSort,
                row.DisplayMatch,
                row.DisplaySort,
                row.DisplayBucket,
                row.TypeBucket,
                row.ReferenceFragment,
            });

        var before = await keys.ToArrayAsync(TestCancellationToken);
        RequireOutcome(2, before.Length);
        RequireOutcome(false, before.Any(row => row.ReferenceFragment is null));

        // Act
        await ReplaceAsync(store, id, Body("team", second, first));

        // Assert
        await using var reader = Context(database, connection);
        var reloaded = await CreateStore(reader)
            .GetAsync(Scope, ScimMembershipValues.Group, id, TestCancellationToken);

        Assert.NotNull(reloaded);
        var members = reloaded
            .Resource
            .GetProperty("members")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            new[] { second, first },
            members.Select(member => member
                .GetProperty("value")
                .GetString()));

        Assert.All(
            members,
            member => Assert.Equal(
                "label-"
                + member
                    .GetProperty("value")
                    .GetString(),
                member
                    .GetProperty("display")
                    .GetString()));

        Assert.Equal(before.Reverse(), await keys.ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("parent", false, 0)]
    [DatabaseLines("renamed", true, 1)]
    public async Task ReplaceAsync_OneMemberRemoved_RevisesTheSurvivingBranchOnlyWhenTheParentIsRenamed(
        int databaseLevel,
        int efLevel,
        string name,
        bool loadsRetained,
        int revisionStep
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var setup = Context(database, connection);
        var store = CreateStore(setup);
        var removed = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "removed" });
        var retained = await CreateAsync(
            store,
            ScimMembershipValues.User,
            new JsonObject { ["userName"] = "retained" });

        var child = await CreateAsync(store, ScimMembershipValues.Group, Body("child", retained));
        var parent = await CreateAsync(store, ScimMembershipValues.Group, Body("parent", child, removed));
        var before = await store.GetAsync(Scope, ScimMembershipValues.User, retained, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        await using var writer = Context(database, connection);
        var loadedRetained = false;
        writer.ChangeTracker.Tracked += (_, change) =>
        {
            if (change.Entry.Entity is ScimResourceRecord row
                && row.Id == retained)
            {
                loadedRetained = true;
            }
        };

        // Act
        await ReplaceAsync(CreateStore(writer), parent, Body(name, child));

        // Assert
        Assert.Equal(loadsRetained, loadedRetained);
        await using var reader = Context(database, connection);
        var after = await CreateStore(reader)
            .GetAsync(Scope, ScimMembershipValues.User, retained, TestCancellationToken);

        Assert.NotNull(after);
        Assert.Equal(before.Revision + revisionStep, after.Revision);
        Assert.Equal("indirect", Groups(after)[parent]);
        var former = await CreateStore(reader)
            .GetAsync(Scope, ScimMembershipValues.User, removed, TestCancellationToken);

        Assert.NotNull(former);
        Assert.False(former.Resource.TryGetProperty("groups", out _));
    }

    private static Dictionary<string, string> Groups(
        ScimResourceSnapshot row
    ) => row
        .Resource
        .GetProperty("groups")
        .EnumerateArray()
        .ToDictionary(
            item => Assert.IsType<string>(
                item
                    .GetProperty("value")
                    .GetString(),
                exactMatch: false),
            item => Assert.IsType<string>(
                item
                    .GetProperty("type")
                    .GetString(),
                exactMatch: false));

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

    private static JsonObject Body(
        string name,
        params string[] members
    ) => new()
    {
        ["displayName"] = name,
        ["members"] = new JsonArray(
            members
                .Select(id => new JsonObject { ["value"] = id })
                .ToArray<JsonNode?>()),
    };

    private static async Task<string> CreateAsync(
        EfScimStore<DbContext> store,
        ScimResourceTypeDefinition type,
        JsonObject body,
        ScimProvisioningScope? scope = null
    )
    {
        var row = await store.CreateAsync(scope ?? Scope, type, Bind(type, body), TestCancellationToken);

        return Assert.IsType<string>(
            row
                .Resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private static Task<ScimResourceSnapshot> ReplaceAsync(
        EfScimStore<DbContext> store,
        string id,
        JsonObject body
    ) => store.ReplaceAsync(
        Scope,
        ScimMembershipValues.Group,
        id,
        Bind(ScimMembershipValues.Group, body),
        null,
        TestCancellationToken);

    private static ScimResourceInput Bind(
        ScimResourceTypeDefinition type,
        JsonObject body
    )
    {
        body["schemas"] = new JsonArray(JsonValue.Create(type.BaseSchema.Id));
        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type);
    }

    private static EfScimStore<DbContext> CreateStore(
        DbContext db
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static DbContext Context(
        ScimTestDatabase database,
        DbConnection connection
    ) => new(
        database
            .UseHost(new DbContextOptionsBuilder(), connection)
            .UseScimStore("Member_")
            .Options);

    private static async Task<DbConnection> OpenAsync(
        ScimTestDatabase database
    )
    {
        var connection = database.CreateScimConnection();
        await connection.OpenAsync(TestCancellationToken);
        await using var db = Context(database, connection);
        await db.Database.EnsureCreatedAsync(TestCancellationToken);

        return connection;
    }

    // WHY: A callback of a case holds this instead of the database variable that the case disposes.
    private sealed class CaseContexts
    {
        private readonly ScimTestDatabase _database;

        internal CaseContexts(
            ScimTestDatabase database
        )
        {
            _database = database;
        }

        internal DbConnection Connect() => _database.CreateScimConnection();

        internal DbContext Open(
            DbConnection connection
        ) => Context(_database, connection);
    }

    private sealed class ReleaseGroupNames : ScimJournalPolicy
    {
        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => path is "groups.display" or "members.value";
    }

    private sealed class PrearrangedTelemetry : IScimEndpointAuthenticationPolicy
    {
        public ScimEndpointAuthentication ChooseAuthentication(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            JsonElement certificateInfo
        )
        {
            if (applicationType != "telemetry")
            {
                throw new InvalidOperationException("The arranged endpoint app is not a telemetry app.");
            }

            return ScimEndpointAuthentication.Prearranged;
        }
    }

    private sealed class HeldMapping : IScimMembershipMapping<DbContext>
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            ScimMembershipChangeSet changes,
            CancellationToken cancellationToken
        )
        {
            Entered.SetResult();
            return Release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class RecordingMapping : IScimMembershipMapping<DbContext>
    {
        public int Calls { get; private set; }
        public ScimMembershipChangeSet? Last { get; private set; }
        public bool Reject { get; set; }

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            ScimMembershipChangeSet changes,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            Last = changes;
            if (Reject)
            {
                throw new InvalidOperationException("The mapping declined the change.");
            }

            return Task.CompletedTask;
        }
    }
}
