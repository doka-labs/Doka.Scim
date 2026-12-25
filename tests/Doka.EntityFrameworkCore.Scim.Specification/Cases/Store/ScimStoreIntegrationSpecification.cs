using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimStoreIntegrationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimStoreIntegrationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task Model_HostOmitsAScimSetTableOrColumn_Throws(
        int databaseLevel,
        int efLevel,
        bool omitTable
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        DbContextOptionsBuilder options = omitTable
            ? new DbContextOptionsBuilder<OmittedSetTable>()
            : new DbContextOptionsBuilder<OmittedSetColumn>();

        database
            .UseHost(options, connection)
            .UseScimStore("Store_");

        await using DbContext db = omitTable
            ? new OmittedSetTable(options.Options)
            : new OmittedSetColumn(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_DeliveryCollectionKeyShortened_ThrowsNamingTheColumn(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var options = HostBuilder<ShortenedCollectionKey>(database, connection)
            .UseScimStore("Store_")
            .Options;

        await using var db = new ShortenedCollectionKey(options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("ScimDeliveryMessage.CollectionKey", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_SetDeliveryTransactionColumnOmitted_ThrowsNamingTheColumn(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var options = HostBuilder<OmittedTransaction>(database, connection)
            .UseScimStore("Store_")
            .Options;

        await using var db = new OmittedTransaction(options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("ScimSetDelivery.Transaction", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_SetIndexOmitted_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var options = HostBuilder<OmittedSetIndex>(database, connection)
            .UseScimStore("Store_")
            .Options;

        await using var db = new OmittedSetIndex(options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_FeedDigestShortened_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var options = HostBuilder<ShortenedFeed>(database, connection)
            .UseScimStore("Store_")
            .Options;

        await using var db = new ShortenedFeed(options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_HostNamesTheTargetProofTable_UsesTheHostTableName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var options = HostBuilder<CombinedTarget>(database, connection)
            .UseScimStore("Store_")
            .Options;

        await using var db = new CombinedTarget(options);

        // Act
        var table = db
            .Model
            .FindEntityType(typeof(ScimTargetProofRow))
            ?.GetTableName();

        // Assert
        Assert.Equal("Receiver_ScimTargetProofs", table);
    }

    [Theory]
    [DatabaseLines]
    public async Task EnsureCreated_HostOverridesScimTableNames_KeepsTheOverridesAndPrefixesTheRest(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var db = CreateAliasedHost(database, connection, "Store_");

        // Act
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "Local identity records",
            db
                .Model
                .FindEntityType(typeof(ScimUser))
                ?.GetTableName());

        Assert.Equal(
            "Local \"cursor\" records",
            db
                .Model
                .FindEntityType(typeof(ScimCursorReference))
                ?.GetTableName());

        Assert.Equal(
            "Store_ScimGroups",
            db
                .Model
                .FindEntityType(typeof(ScimGroup))
                ?.GetTableName());
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_OverriddenHostModelReusedUnderAnotherPrefix_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var db = CreateAliasedHost(database, connection, "Store_");
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var wrong = HostBuilder<AliasedHost>(database, connection)
            .UseModel(db.Model)
            .UseScimStore("Other_")
            .Options;

        await using var invalid = new AliasedHost(wrong);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = invalid.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetCreateIfNotExistsScript_PrefixedStore_CreatesOnlyTheMigrationHistoryTable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var db = Create(database, connection, "Test_");
        var history = db.GetService<IHistoryRepository>();

        // Act
        var sql = history.GetCreateIfNotExistsScript();

        // Assert
        Assert.Contains("__EFMigrationsHistory", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Test_Scim", sql, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_HostReplacesTheModelCustomizer_KeepsHostTablesAndPrefixesScimTables(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);

        // WHY: EF Core throws once a process caches twenty internal service providers, and only this case needs this
        // configuration.
        var options = HostBuilder<HostContext>(database, connection)
            .ReplaceService<IModelCustomizer, HostCustomizer>()
            .UseScimStore("Application_")
            .EnableServiceProviderCaching(false)
            .Options;

        await using var db = new HostContext(options);

        // Act
        var model = db.Model;
        var designModel = db.GetService<IDesignTimeModel>()
            .Model;

        // Assert
        Assert.Equal(
            "LocalAccounts",
            model
                .FindEntityType(typeof(HostUser))
                ?.GetTableName());

        Assert.Equal("Application_ScimIdentityReservations", Table(model));
        Assert.Equal(
            "LocalAccounts",
            designModel
                .FindEntityType(typeof(HostUser))
                ?.GetTableName());
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_MorePrefixesThanTheEfCacheHolds_IsReusedForEachPrefix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: The internal EF cache stores about forty SCIM models; sixty distinct prefixes fill it beyond that.
        const int prefixCount = 60;
        await using var connection = OpenConnection(database);
        var first = new IModel[prefixCount];
        for (var index = 0; index < prefixCount; index++)
        {
            await using var db = Create(
                database,
                connection,
                "Reuse" + index.ToString(CultureInfo.InvariantCulture) + "_");

            first[index] = db.Model;
        }

        // Act
        var second = new IModel[prefixCount];
        for (var index = 0; index < prefixCount; index++)
        {
            await using var db = Create(
                database,
                connection,
                "Reuse" + index.ToString(CultureInfo.InvariantCulture) + "_");

            second[index] = db.Model;
        }

        // Assert
        for (var index = 0; index < prefixCount; index++)
        {
            Assert.Same(first[index], second[index]);
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_SameContextTypeWithAlternatingPrefixes_CachesOneModelPerPrefix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);

        // Act
        await using var first = Create(database, connection, "A");
        await using var second = Create(database, connection, "B");
        await using var third = Create(database, connection, "A");

        // Assert
        Assert.Same(first.Model, third.Model);
        Assert.NotSame(first.Model, second.Model);
        Assert.Same(first.GetService<IModelSource>(), second.GetService<IModelSource>());
        Assert.Equal("AScimIdentityReservations", Table(first.Model));
        Assert.Equal("BScimIdentityReservations", Table(second.Model));
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_HostCacheKeyFactory_KeepsTheHostDimensionBesideThePrefix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);

        // Act
        await using var first = CreateCacheContext(database, connection, "A_", 1);
        await using var newer = CreateCacheContext(database, connection, "A_", 2);
        await using var other = CreateCacheContext(database, connection, "B_", 1);
        await using var again = CreateCacheContext(database, connection, "A_", 1);

        // Assert
        Assert.Same(first.Model, again.Model);
        Assert.NotSame(first.Model, newer.Model);
        Assert.NotSame(first.Model, other.Model);
        Assert.Equal("A_ScimIdentityReservations", Table(first.Model));
        Assert.Equal("B_ScimIdentityReservations", Table(other.Model));
        Assert.Same(first.GetService<IModelSource>(), other.GetService<IModelSource>());
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_ResourceRecord_HasNoUniqueKeyOrIndexOnTheWireIdAlone(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var context = Create(database, connection, "MyApp_");

        // Act
        var resource = Assert.IsType<IEntityType>(
            context.Model.FindEntityType(typeof(ScimResourceRecord)),
            exactMatch: false);

        // Assert
        Assert.DoesNotContain(resource.GetKeys(), key => key.Properties is [{ Name: nameof(ScimResourceRecord.Id) }]);
        Assert.DoesNotContain(
            resource.GetIndexes(),
            index => index is { IsUnique: true, Properties: [{ Name: nameof(ScimResourceRecord.Id) }] });
    }

    // WHY: The recovery, the deletion of a referenced endpoint and the exact lookups search by these columns alone.
    // Creating the tables also proves that the engine accepts the length of each index key.
    [Theory]
    [DatabaseLines(typeof(ScimDeliveryMessage), nameof(ScimDeliveryMessage.OperationId))]
    [DatabaseLines(typeof(ScimDeliveryMessage), nameof(ScimDeliveryMessage.RecoveryId))]
    [DatabaseLines(typeof(ScimRecoveryRecord), nameof(ScimRecoveryRecord.Stream))]
    [DatabaseLines(typeof(ScimNoticeRecord), nameof(ScimNoticeRecord.Recovery))]
    [DatabaseLines(typeof(ScimAttributeRecord), nameof(ScimAttributeRecord.ManagerTargetKey))]
    [DatabaseLines(typeof(ScimResourceRecord), nameof(ScimResourceRecord.ExternalKey))]
    [DatabaseLines(typeof(ScimResourceRecord), nameof(ScimResourceRecord.DisplayKey))]
    public async Task EnsureCreatedAsync_ColumnOfALookup_LeadsAnIndex(
        int databaseLevel,
        int efLevel,
        Type entity,
        string column
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var context = Create(database, connection, "Lookup_");

        // Act
        await context.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        Assert.Contains(
            Assert
                .IsType<IEntityType>(context.Model.FindEntityType(entity), exactMatch: false)
                .GetIndexes(),
            index => index.Properties[0].Name == column);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_ExplicitModelOfAnotherPrefix_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var first = Create(database, connection, "Left_");
        var builder = new DbContextOptionsBuilder<HostContext>();
        database
            .UseHost(builder, connection)
            .UseModel(first.Model)
            .UseScimStore("Right_");

        // Act
        var error = Record.Exception(() =>
        {
            using var invalid = new HostContext(builder.Options);
            _ = invalid.Model;
        });

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_ExplicitModelOfTheSamePrefix_IsUsed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var first = Create(database, connection, "Prefix");
        var builder = new DbContextOptionsBuilder<HostContext>();
        database
            .UseHost(builder, connection)
            .UseModel(first.Model)
            .UseScimStore("Prefix");

        await using var matching = new HostContext(builder.Options);

        // Act
        var model = matching.Model;

        // Assert
        Assert.Same(first.Model, model);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_ExternalServiceProviderUnderItsBoundPrefix_UsesThatPrefix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var builder = new DbContextOptionsBuilder<HostContext>();
        await using var services = UseBoundServices(database, connection, builder, "Bound_");
        await using var good = new HostContext(builder.Options);

        // Act
        var table = Table(good.Model);

        // Assert
        Assert.Equal("Bound_ScimIdentityReservations", table);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_ExternalServiceProviderUnderAnotherPrefix_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var builder = new DbContextOptionsBuilder<HostContext>();
        await using var services = UseBoundServices(database, connection, builder, "Bound_");
        await using var good = new HostContext(builder.Options);
        _ = good.Model;
        builder.UseScimStore("Other_");

        // Act
        var error = Record.Exception(() =>
        {
            using var invalid = new HostContext(builder.Options);
            _ = invalid.Model;
        });

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_ExactWireIdentityClaimedAgain_RejectsOnlyThatDuplicate(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var first = Create(database, connection, "");
        await first.Database.EnsureCreatedAsync(cancellationToken);
        await ClaimAsync(
            first,
            () =>
            {
                ScimIdentityReservation.Stage(first, "t", "s", "Opaque-A");
                ScimIdentityReservation.Stage(first, "t", "s", "opaque-a");
                ScimIdentityReservation.Stage(first, "ts", "x", "Opaque-A");
                ScimIdentityReservation.Stage(first, "t", "sx", "Opaque-A");
            },
            rollback: false,
            cancellationToken);

        await using var restarted = Create(database, connection, "");

        // Act
        var error = await Record.ExceptionAsync(() => ClaimAsync(
            restarted,

            // WHY: xUnit runs the delegate before the call returns, while restarted is still alive.
            // ReSharper disable once AccessToDisposedClosure
            () => ScimIdentityReservation.Stage(restarted, "t", "s", "Opaque-A"),
            rollback: false,
            cancellationToken));

        // Assert
        Assert.IsType<DbUpdateException>(error);
        Assert.Equal(
            4,
            await first
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_ClaimRolledBack_ReleasesTheIdentityForANewClaim(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using (var first = Create(database, connection, "A"))
        {
            await first.Database.EnsureCreatedAsync(cancellationToken);
            await ClaimAsync(
                first,
                () => ScimIdentityReservation.Stage(first, "t", "s", "opaque"),
                rollback: true,
                cancellationToken);
        }

        await using var second = Create(database, connection, "A");

        // Act
        await ClaimAsync(
            second,
            () => ScimIdentityReservation.Stage(second, "t", "s", "opaque"),
            rollback: false,
            cancellationToken);

        // Assert
        await using var restarted = Create(database, connection, "A");
        Assert.Equal(
            1,
            await restarted
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_TrackedReservationDeleted_ThrowsAndKeepsTheReservation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var second = await CreateWithRemovedReservationAsync(database, connection, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => second.SaveChangesAsync(cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var restarted = Create(database, connection, "A");
        Assert.Equal(
            1,
            await restarted
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_TrackedReservationDeleted_ThrowsAndKeepsTheReservation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var second = await CreateWithRemovedReservationAsync(database, connection, cancellationToken);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => second.SaveChanges());

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var restarted = Create(database, connection, "A");
        Assert.Equal(
            1,
            await restarted
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_InterceptorDeletesAReservation_RejectsAndRollsBackTheHostChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using (var setup = Create(database, connection, "A"))
        {
            await setup.Database.EnsureCreatedAsync(cancellationToken);
            setup.Users.Add(new HostUser { Id = 1 });
            await ClaimAsync(
                setup,
                () => ScimIdentityReservation.Stage(setup, "tenant", "source", "protected-id"),
                rollback: false,
                cancellationToken);
        }

        var options = new DbContextOptionsBuilder<HostContext>();
        database
            .UseHost(options, connection)
            .UseScimStore("A")
            .AddInterceptors(new LateDeleteInterceptor());

        await using var changing = new HostContext(options.Options);
        changing.Users.Add(new HostUser { Id = 2 });

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => changing.SaveChanges());

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var check = Create(database, connection, "A");
        Assert.Equal(1, check.Users.Count());
        Assert.Equal(
            1,
            check
                .Set<ScimIdentityReservation>()
                .Count());
    }

    [Theory]
    [DatabaseLines("")]
    [DatabaseLines("forbidden-bulkId-value")]
    [DatabaseLines("..")]
    [DatabaseLines("a\\b")]
    public async Task Stage_UnaddressableLocalIdentifier_ThrowsWithoutTrackingAnEntry(
        int databaseLevel,
        int efLevel,
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var host = Create(database, connection, "");

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => ScimIdentityReservation.Stage(host, "t", "s", id));

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [DatabaseLines]
    public async Task SqlQueryRaw_UnmappedResultType_ReturnsTheRowWithoutMappingTheType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var db = Create(database, connection, "Store_");
        var total = "SELECT 7 AS " + database.QuoteIdentifier("Total");

        // Act
        var result = db
            .Database
            .SqlQueryRaw<HostProjection>(total)
            .Single();

        // Assert
        Assert.Equal(7, result.Total);
        Assert.Null(db.Model.FindEntityType(typeof(HostProjection)));
    }

    [Theory]
    [DatabaseLines("")]
    [DatabaseLines("ScimProvider_")]
    [DatabaseLines("MyApp_")]
    [DatabaseLines("InstanceA_")]
    public async Task EnsureCreated_Prefix_CreatesOneReservationTableUnderTheRuntimeAndDesignName(
        int databaseLevel,
        int efLevel,
        string prefix
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var db = Create(database, connection, prefix);

        // Act
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        var designModel = db.GetService<IDesignTimeModel>()
            .Model;

        Assert.Equal(prefix + "ScimIdentityReservations", Table(db.Model));
        Assert.Equal(Table(db.Model), Table(designModel));
        var physical = await database.ListTablesAsync(cancellationToken);
        Assert.Equal(1, physical.Count(name => name == Table(db.Model)));
    }

    [Theory]
    [DatabaseLines]
    public async Task AddDbContext_ScimStoreConfigured_KeepsTheHostProviderConnectionAndPrefix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: The options callback below is kept by the service registration; it binds the method of the database
        // instead of capturing the variable that this method disposes.
        Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
        await using var connection = OpenConnection(database);
        var services = new ServiceCollection();

        // WHY: The options callback runs only while the provider built from these services is alive, and that
        // provider is disposed before connection.
        // ReSharper disable once AccessToDisposedClosure
        services.AddDbContext<HostContext>(configure => useHost(configure, connection)
            .UseScimStore("MyApp_"));

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        // Act
        var context = scope.ServiceProvider.GetRequiredService<HostContext>();
        await context.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        Assert.Equal(database.ProviderName, context.Database.ProviderName);
        Assert.Same(connection, context.Database.GetDbConnection());
        Assert.Equal("MyApp_ScimIdentityReservations", Table(context.Model));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetDifferences_PrefixedHostModel_CreatesTheHostTableAndThePrefixedScimTables(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var context = Create(database, connection, "Store_");
        var designModel = context.GetService<IDesignTimeModel>()
            .Model;

        // Act
        var tables = CreatedTables(GetInitialDifferences(context, designModel));

        // Assert
        Assert.Equal(ModeledTables(designModel), tables);
        Assert.All(
            tables,
            name => Assert.True(name == "Users" || name.StartsWith("Store_Scim", StringComparison.Ordinal)));

        Assert.Contains("Store_ScimUsers", tables);
        Assert.Contains("Store_ScimGroups", tables);
        Assert.Contains("Store_ScimJournalEntries", tables);
        Assert.Contains("Store_ScimIdentityReservations", tables);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetDifferences_HostModel_CreatesNoTablesUntilApplied(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var context = Create(database, connection, "Store_");
        var designModel = context.GetService<IDesignTimeModel>()
            .Model;

        // Act
        _ = GetInitialDifferences(context, designModel);

        // Assert
        var physical = await database.ListTablesAsync(cancellationToken);
        Assert.Equal(0, physical.Count(name => ScimStoreIntegrationValues.MigrationProbe.Contains(name)));
    }

    [Theory]
    [DatabaseLines]
    public async Task Generate_HostMigrationApplied_CreatesExactlyTheModeledTables(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await using var context = Create(database, connection, "Store_");
        var designModel = context.GetService<IDesignTimeModel>()
            .Model;

        var operations = GetInitialDifferences(context, designModel);

        // Act
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(operations, designModel);

        foreach (var migrationCommand in commands)
        {
            await using var apply = connection.CreateCommand();
            apply.CommandText = migrationCommand.CommandText;
            await apply.ExecuteNonQueryAsync(cancellationToken);
        }

        // Assert
        var physical = await database.ListTablesAsync(cancellationToken);
        Assert.Equal(2, physical.Count(name => ScimStoreIntegrationValues.MigrationProbe.Contains(name)));
        Assert.Equal(
            CreatedTables(operations)
                .Order(StringComparer.Ordinal),
            physical.Order(StringComparer.Ordinal));
    }

    private static IReadOnlyList<MigrationOperation> GetInitialDifferences(
        HostContext context,
        IModel designModel
    ) => context
        .GetService<IMigrationsModelDiffer>()
        .GetDifferences(null, designModel.GetRelationalModel());

    private static string[] CreatedTables(
        IEnumerable<MigrationOperation> operations
    ) => operations
        .OfType<CreateTableOperation>()
        .Select(operation => operation.Name)
        .Order()

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    // WHY: The membership graph adds workset types that hold intermediate results at run time and map to no table.
    private static string[] ModeledTables(
        IModel designModel
    ) => designModel
        .GetEntityTypes()
        .Select(entity => entity.GetTableName())
        .OfType<string>()
        .Distinct()
        .Order()

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static async Task<HostContext> CreateWithRemovedReservationAsync(
        ScimTestDatabase database,
        DbConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using (var first = Create(database, connection, "A"))
        {
            await first.Database.EnsureCreatedAsync(cancellationToken);
        }

        var second = Create(database, connection, "A");
        await ClaimAsync(
            second,
            () => ScimIdentityReservation.Stage(second, "t", "s", "opaque"),
            rollback: false,
            cancellationToken);

        second.ChangeTracker.Clear();
        var record = await second
            .Set<ScimIdentityReservation>()
            .SingleAsync(cancellationToken);

        second.Remove(record);

        return second;
    }

    private static AliasedHost CreateAliasedHost(
        ScimTestDatabase database,
        DbConnection connection,
        string prefix
    )
    {
        var options = HostBuilder<AliasedHost>(database, connection)
            .UseScimStore(prefix)
            .Options;

        return new AliasedHost(options);
    }

    private static CacheContext CreateCacheContext(
        ScimTestDatabase database,
        DbConnection connection,
        string prefix,
        int generation
    )
    {
        var options = HostBuilder<CacheContext>(database, connection)
            .ReplaceService<IModelCacheKeyFactory, HostModelKey>()
            .UseScimStore(prefix)
            .Options;

        return new CacheContext(options, generation);
    }

    private static ServiceProvider UseBoundServices(
        ScimTestDatabase database,
        DbConnection connection,
        DbContextOptionsBuilder<HostContext> builder,
        string prefix
    )
    {
        database.UseHost(builder, connection);

        // WHY: The configured extensions register the same Entity Framework services as the provider's own
        // registration methods, without naming the engine.
        var services = new ServiceCollection()
            .AddConfiguredProvider(builder.Options)
            .AddScimStoreServices(prefix)
            .BuildServiceProvider();

        builder
            .UseInternalServiceProvider(services)
            .UseScimStore(prefix);

        return services;
    }

    private static async Task ClaimAsync(
        HostContext db,
        Action stage,
        bool rollback,
        CancellationToken cancellationToken
    )
    {
        var session = db.GetService<ScimCreateSession>();
        session.Start();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            session.Bind(transaction);
            stage();
            session.AllowSave();
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            session.AllowTransactionEnd();
            if (rollback)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            else
            {
                await transaction.CommitAsync(cancellationToken);
            }

            db.ChangeTracker.Clear();
        }
        finally
        {
            session.Finish();
        }
    }

    private static string? Table(
        IModel model
    ) => model
        .FindEntityType(typeof(ScimIdentityReservation))
        ?.GetTableName();

    private static DbConnection OpenConnection(
        ScimTestDatabase database
    )
    {
        var connection = database.CreateScimConnection();
        connection.Open();

        return connection;
    }

    private static HostContext Create(
        ScimTestDatabase database,
        DbConnection connection,
        string prefix
    )
    {
        var options = HostBuilder<HostContext>(database, connection)
            .UseScimStore(prefix)
            .Options;

        return new HostContext(options);
    }

    private static DbContextOptionsBuilder<TContext> HostBuilder<TContext>(
        ScimTestDatabase database,
        DbConnection connection
    )
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.UseHost(builder, connection);

        return builder;
    }

    private sealed class OmittedSetTable : DbContext
    {
        public OmittedSetTable(
            DbContextOptions options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder.Ignore<ScimSetDelivery>();
    }

    private sealed class OmittedSetColumn : DbContext
    {
        public OmittedSetColumn(
            DbContextOptions options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<ScimSetDelivery>()
            .Ignore(row => row.Digest);
    }

    private sealed class ShortenedCollectionKey : DbContext
    {
        public ShortenedCollectionKey(
            DbContextOptions<ShortenedCollectionKey> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<ScimDeliveryMessage>()
            .Property(row => row.CollectionKey)
            .HasMaxLength(32);
    }

    private sealed class OmittedTransaction : DbContext
    {
        public OmittedTransaction(
            DbContextOptions<OmittedTransaction> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<ScimSetDelivery>()
            .Ignore(row => row.Transaction);
    }

    private sealed class OmittedSetIndex : DbContext
    {
        public OmittedSetIndex(
            DbContextOptions<OmittedSetIndex> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            var set = modelBuilder.Entity<ScimSetDelivery>()
                .Metadata;

            set.RemoveIndex(
                set
                    .GetIndexes()
                    .Single(index => index.Properties is [{ Name: nameof(ScimSetDelivery.Releasable) }]));
        }
    }

    private sealed class ShortenedFeed : DbContext
    {
        public ShortenedFeed(
            DbContextOptions<ShortenedFeed> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<ScimSetDelivery>()
            .Property(row => row.Feed)
            .HasMaxLength(16);
    }

    private sealed class AliasedHost : DbContext
    {
        public AliasedHost(
            DbContextOptions<AliasedHost> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<ScimUser>()
                .ToTable("Local identity records");

            modelBuilder
                .Entity<ScimCursorReference>()
                .ToTable("Local \"cursor\" records");
        }
    }

    private sealed class CombinedTarget : DbContext
    {
        public CombinedTarget(
            DbContextOptions<CombinedTarget> options
        ) : base(options) { }

        // WHY: Entity Framework discovers the entity set through this property.
        [UsedImplicitly]
        public DbSet<ScimTargetProofRow> TargetProofs => Set<ScimTargetProofRow>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder.AddScimTargetReceipts("Receiver_");
    }

    // WHY: Entity Framework creates the customizer as a replaced service.
    [UsedImplicitly]
    private sealed class HostCustomizer : RelationalModelCustomizer
    {
        public HostCustomizer(
            ModelCustomizerDependencies dependencies
        ) : base(dependencies) { }

        public override void Customize(
            ModelBuilder modelBuilder,
            DbContext context
        )
        {
            base.Customize(modelBuilder, context);
            modelBuilder
                .Entity<HostUser>()
                .ToTable("LocalAccounts");
        }
    }

    private sealed class CacheContext : DbContext
    {
        public CacheContext(
            DbContextOptions<CacheContext> options,
            int generation
        ) : base(options)
        {
            Generation = generation;
        }

        internal int Generation { get; }
    }

    // WHY: Entity Framework creates the factory as a replaced service.
    [UsedImplicitly]
    private sealed class HostModelKey : IModelCacheKeyFactory
    {
        public object Create(
            DbContext context,
            bool designTime
        ) => (context.GetType(), ((CacheContext)context).Generation, designTime);
    }

    private sealed class LateDeleteInterceptor : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result
        )
        {
            var context = Assert.IsType<DbContext>(eventData.Context, exactMatch: false);
            context.Remove(
                context
                    .Set<ScimIdentityReservation>()
                    .Single());

            return result;
        }
    }

    private sealed class HostProjection
    {
        public int Total { get; init; }
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }

        public DbSet<HostUser> Users => Set<HostUser>();

        [UsedImplicitly]
        public DbSet<ScimUser> ScimUsers => Set<ScimUser>();

        [UsedImplicitly]
        public DbSet<ScimGroup> ScimGroups => Set<ScimGroup>();

        // WHY: The cases give the host rows their keys, and SQL Server rejects an explicit value for an identity
        // column; the key is therefore not generated on any engine.
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<HostUser>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private sealed class HostUser
    {
        public int Id { get; init; }
    }
}
