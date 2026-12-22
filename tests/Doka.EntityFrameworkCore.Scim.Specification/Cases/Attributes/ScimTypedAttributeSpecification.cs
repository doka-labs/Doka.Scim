using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTypedAttributeSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimTypedAttributeSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_AfterContextRestart_ReturnsAllTypesAndListBoundaries(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        await StageReloadDocumentAsync(database, connection, cancellationToken);
        await using var read = Context(database, connection);

        // Act
        var actual = await ScimAttributeRepository.ReadAsync(
            read,
            Shared.Scope,
            "opaque",
            Shared.Type,
            null,
            cancellationToken);

        // Assert
        var expected = Assert.IsType<JsonNode>(JsonNode.Parse(Shared.ReloadDocument), exactMatch: false);
        expected["payload"] = "AP8=";
        Assert.True(JsonNode.DeepEquals(expected, actual));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_TypeWithAnotherBaseSchema_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        await StageReloadDocumentAsync(database, connection, cancellationToken);
        await using var read = Context(database, connection);
        var unauthorizedType = new ScimResourceTypeDefinition(
            "Entry",
            "/Entries",
            new ScimSchemaDefinition("urn:example:Different", "Entry", []));

        // Act
        var actual = await ScimAttributeRepository.ReadAsync(
            read,
            Shared.Scope,
            "opaque",
            unauthorizedType,
            null,
            cancellationToken);

        // Assert
        Assert.Null(actual);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_AnotherSourceOfTheSameTenant_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        await StageReloadDocumentAsync(database, connection, cancellationToken);
        await using var read = Context(database, connection);

        // Act
        var actual = await ScimAttributeRepository.ReadAsync(
            read,
            new ScimProvisioningScope("tenant", "another-feed", "actor"),
            "opaque",
            Shared.Type,
            null,
            cancellationToken);

        // Assert
        Assert.Null(actual);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_AnotherTenantWithTheSameSource_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        await StageReloadDocumentAsync(database, connection, cancellationToken);
        await using var read = Context(database, connection);

        // Act
        var actual = await ScimAttributeRepository.ReadAsync(
            read,
            new ScimProvisioningScope("another-tenant", "feed", "actor"),
            "opaque",
            Shared.Type,
            null,
            cancellationToken);

        // Assert
        Assert.Null(actual);
    }

    [Theory]
    [DatabaseLines]
    public async Task StageCreateAsync_BinaryValue_StoresOnlyTheBytesInThePrefixedAttributeTable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);

        // Act
        await StageReloadDocumentAsync(database, connection, cancellationToken);

        // Assert
        await using var read = Context(database, connection);
        var dbRow = await read
            .Set<ScimAttributeRecord>()
            .SingleAsync(row => row.AttributePath == "payload", cancellationToken);

        Assert.Equal(new byte[] { 0, 255 }, dbRow.BinaryValue);
        Assert.Null(dbRow.TextValue);
        Assert.Equal(
            "Lab_ScimAttributeValues",
            Assert
                .IsType<IEntityType>(read.Model.FindEntityType(typeof(ScimAttributeRecord)), exactMatch: false)
                .GetTableName());
    }

    [Theory]
    [DatabaseLines]
    public async Task AttributeOrderKeys_StagedNumbersAndOffsetTimestamps_OrderNumbersExactlyWithoutTimestampRounding(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        await using var db = Context(database, connection);
        const string body = """
            {"schemas":["urn:example:Entry"],
             "cost":[1.25,1.250001,-1.25,-1.250001,0.0,1.0e-9999999999999999999999,1.0e9999999999999999999999,125.0e-2],
             "stamp":["0000-01-01T00:00:00+01:00","-0001-12-31T23:00:00Z","-0001-12-31T23:00:00.000000000001Z",
             "0000-01-01T00:00:00"]}
            """;

        await StageAsync(db, Shared.Scope, "A", body, cancellationToken);

        // Act
        var numbers = await db
            .Set<ScimAttributeRecord>()
            .Where(r => r.AttributePath == "cost")
            .OrderBy(r => r.NumberOrder)
            .ThenBy(r => r.Position)
            .Select(r => r.Position)
            .ToArrayAsync(cancellationToken);

        var instants = await db
            .Set<ScimAttributeRecord>()
            .Where(r => r.AttributePath == "stamp" && r.HasTimeZone == true)
            .OrderBy(r => r.DateTimeOrder)
            .ThenBy(r => r.Position)
            .ToArrayAsync(cancellationToken);

        var withoutZone = await db
            .Set<ScimAttributeRecord>()
            .Where(r => r.HasTimeZone == false)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal([3, 2, 4, 5, 0, 7, 1, 6], numbers);
        Assert.Equal(3, instants.Length);
        Assert.Equal(instants[0].DateTimeOrder, instants[1].DateTimeOrder);
        Assert.False(
            Assert
                .IsType<byte[]>(instants[1].DateTimeOrder, exactMatch: false)
                .SequenceEqual(Assert.IsType<byte[]>(instants[2].DateTimeOrder, exactMatch: false)));

        Assert.Single(withoutZone);
    }

    [Theory]
    [DatabaseLines]
    public async Task StageCreateAsync_ProtectedCustomValue_IsRejectedWithoutDisclosureAndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);

        // Act
        Exception? failure;
        await using (var db = Context(database, connection))
        {
            failure = await Record.ExceptionAsync(() => StageAsync(
                db,
                Shared.Scope,
                "secret",
                """{"schemas":["urn:example:Entry"],"secret":"test-value-private"}""",
                cancellationToken));
        }

        // Assert
        var error = Assert.IsType<InvalidOperationException>(failure);
        Assert.DoesNotContain("test-value-private", error.Message, StringComparison.Ordinal);
        await using var check = Context(database, connection);
        Assert.Empty(
            await check
                .Set<ScimAttributeRecord>()
                .ToListAsync(cancellationToken));

        Assert.Empty(
            await check
                .Set<ScimResourceRecord>()
                .ToListAsync(cancellationToken));
    }

    // WHY: A rolled-back replace, a committed replace and a committed delete form one sequence; the contract is that
    // attribute changes share the write transaction, so only committed changes become visible.
    [Theory]
    [DatabaseLines]
    public async Task StageReplaceAndDelete_RolledBackThenCommittedWrites_ShareTheWriteTransaction(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        const string original =
            """{"schemas":["urn:example:Entry"],"items":[{"label":"A","ids":[1,2]},{"label":"B"}],"state":true}""";

        const string replacement =
            """{"schemas":["urn:example:Entry","urn:example:Other"],"label":"new","urn:example:Other":"""
            + """{"label":"ext"},"items":[{}]}""";

        await using (var first = Context(database, connection))
        {
            await StageAsync(first, Shared.Scope, "A", original, cancellationToken);
        }

        // Act
        await using (var update = Context(database, connection))
        {
            await MutateAsync(update, "A", replacement, commit: false, cancellationToken);
        }

        JsonNode? afterRollback;
        await using (var update = Context(database, connection))
        {
            afterRollback = await ScimAttributeRepository.ReadAsync(
                update,
                Shared.Scope,
                "A",
                Shared.Type,
                null,
                cancellationToken);

            await MutateAsync(update, "A", replacement, commit: true, cancellationToken);
        }

        JsonNode? afterCommit;
        await using (var delete = Context(database, connection))
        {
            afterCommit = await ScimAttributeRepository.ReadAsync(
                delete,
                Shared.Scope,
                "A",
                Shared.Type,
                null,
                cancellationToken);

            await MutateAsync(delete, "A", null, commit: true, cancellationToken);
        }

        // Assert
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), afterRollback));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(replacement), afterCommit));
        await using var check = Context(database, connection);
        Assert.Empty(
            await check
                .Set<ScimAttributeRecord>()
                .ToListAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ParentNumber_ParentNodeOfAnotherResource_IsRejectedByTheScopedSelfForeignKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        await using var db = Context(database, connection);
        await StageAsync(
            db,
            Shared.Scope,
            "one",
            """{"schemas":["urn:example:Entry"],"items":[{"label":"only one has this third node"}]}""",
            cancellationToken);

        await StageAsync(db, Shared.Scope, "two", """{"schemas":["urn:example:Entry"]}""", cancellationToken);
        var key = ScimIdentityReservation.KeyFor("tenant", "feed", "two");
        var quote = database.QuoteIdentifier;
        var command = $"UPDATE {quote("Lab_ScimAttributeValues")} SET {quote("ParentNumber")} = 3 "
            + $"WHERE {quote("StorageKey")} = {{0}} AND {quote("NodeNumber")} = 1";

        // Act
        var errorFailure = await Record.ExceptionAsync(() => db.Database.ExecuteSqlRawAsync(
            command,
            [key],
            cancellationToken));

        // Assert
        var error = Assert.IsType<DbException>(errorFailure, exactMatch: false);
        Assert.True(database.IsForeignKeyViolation(error));
    }

    private static async Task StageReloadDocumentAsync(
        ScimTestDatabase database,
        DbConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using var write = Context(database, connection);
        await StageAsync(write, Shared.Scope, "opaque", Shared.ReloadDocument, cancellationToken);
    }

    private static async Task MutateAsync(
        DbContext db,
        string id,
        string? replacement,
        bool commit,
        CancellationToken cancellationToken
    )
    {
        var resource = await db
            .Set<ScimResourceRecord>()
            .SingleAsync(row => row.Id == id, cancellationToken);

        var session = db.GetService<ScimCreateSession>();
        session.Start();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        session.Bind(tx);
        try
        {
            if (replacement is null)
            {
                await ScimAttributeRepository.StageDeleteAsync(db, resource, session, cancellationToken);
            }
            else
            {
                var input = ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(replacement), Shared.Type);
                await ScimAttributeRepository.StageReplaceAsync(
                    db,
                    resource,
                    Shared.Type,
                    input,
                    session,
                    Shared.Scope.ServiceBase,
                    null,
                    null,
                    cancellationToken);
            }

            session.AllowSave();
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            session.AllowTransactionEnd();
            if (commit)
            {
                await tx.CommitAsync(cancellationToken);
                db.ChangeTracker.AcceptAllChanges();
            }
            else
            {
                await tx.RollbackAsync(cancellationToken);
            }
        }
        finally
        {
            session.Finish();
        }
    }

    private static async Task StageAsync(
        DbContext db,
        ScimProvisioningScope scope,
        string id,
        string body,
        CancellationToken cancellationToken
    )
    {
        var input = ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), Shared.Type);
        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);
        var resource = new ScimResourceRecord
        {
            StorageKey = key,
            TenantId = scope.TenantId,
            SourceId = scope.SourceId,
            Id = id,
            ResourceType = Shared.Type.Name,
            BaseSchemaId = Shared.Type.BaseSchema.Id,
            ResourceEndpoint = Shared.Type.Endpoint,
            CreatedUtcTicks = 1,
            ModifiedUtcTicks = 1,
            Revision = 1,
        };

        ScimIdentitySearchKeys.Apply(resource, scope, ScimTextOrder.CodePoint);
        var session = db.GetService<ScimCreateSession>();
        session.Start();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        session.Bind(tx);
        try
        {
            // WHY: The membership graph links each resource to the inventory row of its source, which the store
            // unit creates before its first write; this arrangement stages below the unit and adds the row itself.
            if (!await db
                .Set<ScimJournalInventory>()
                .AnyAsync(row => row.Id == resource.InventoryDigest, cancellationToken))
            {
                var inventory = new ScimJournalInventory(resource.InventoryDigest, scope.TenantId, scope.SourceId);
                session.Approve(db.Add(inventory));
            }

            ScimIdentityReservation.Stage(db, scope.TenantId, scope.SourceId, id);
            session.Approve(db.Add(resource));
            await ScimAttributeRepository.StageCreateAsync(
                db,
                resource,
                Shared.Type,
                input,
                session,
                scope.ServiceBase,
                null,
                null,
                cancellationToken);

            session.AllowSave();
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            session.AllowTransactionEnd();
            await tx.CommitAsync(cancellationToken);
            db.ChangeTracker.AcceptAllChanges();
        }
        finally
        {
            session.Finish();
        }
    }

    private static DbContext Context(
        ScimTestDatabase database,
        DbConnection connection
    ) => new(
        database
            .UseHost(new DbContextOptionsBuilder(), connection)
            .UseScimStore("Lab_")
            .Options);

    private static async Task<DbConnection> OpenAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    )
    {
        var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var db = Context(database, connection);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        return connection;
    }
}

file static class Shared
{
    internal const string ReloadDocument = """
        {"schemas":["urn:example:Entry","urn:example:Other"],"label":"",
        "urn:example:Other":{"label":"\u0000e\u0301\ud83c\udf0d"},
         "cost":[0.00000000000000000000000000000000001,-2.5e30],
         "counter":12345678901234567890123456789012345678901234567890,
         "state":false,"payload":"AP8","target":"../Devices/AbC","stamp":["-0001-12-31T23:59:59.99999999999-01:30"],
         "items":[{"label":"A","ids":[2,1]},{"label":"B","ids":[1,2]},{}]}
        """;

    internal static readonly ScimResourceTypeDefinition Type = new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:Entry",
            "Entry",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("cost", ScimAttributeType.FractionalNumber, multiValued: true),
                new ScimAttributeDefinition("stamp", ScimAttributeType.DateTime, multiValued: true),
                new ScimAttributeDefinition("counter", ScimAttributeType.WholeNumber),
                new ScimAttributeDefinition("payload", ScimAttributeType.Binary),
                new ScimAttributeDefinition("target", ScimAttributeType.Reference, referenceTypes: ["uri"]),
                new ScimAttributeDefinition("state", ScimAttributeType.Boolean),
                new ScimAttributeDefinition("secret", ScimAttributeType.Text, requiresProtectedStorage: true),
                new ScimAttributeDefinition(
                    "items",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("ids", ScimAttributeType.WholeNumber, multiValued: true),
                    ]),
            ]),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    "urn:example:Other",
                    "Other",
                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                false),
        ]);

    internal static readonly ScimProvisioningScope Scope = new(
        "tenant",
        "feed",
        "actor",
        serviceBase: new Uri("https://scim.example/v2/"));
}
