using Doka.Scim.Accounts;
using Doka.Scim.ReferenceHost;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>The migrations of the sample hosts on an empty database and on one with rows of the first build.</summary>
public sealed partial class SampleMigrationTests
{
    // WHY: The first build does not know the columns the migration adds. The empty SQL mode of the caller fills the
    // columns that do not matter here with their implicit default.
    private const string FirstBuildRows = """
        INSERT INTO @ScimDeliveryMessages
            (Id, Pipeline, OperationId, Tenant, Source, Target, Mapping, Generation, ResourceId, Sequence, Payload)
        VALUES
            ('stored', 'route-a', 'one-route', 't', 's', 'o', 'm', 1, 'd', 1, '{{}}'),
            ('removed', 'route-a', 'other', 't', 's', 'o', 'm', 1, 'd', 2, NULL),
            ('first', 'route-a', 'two-routes', 't', 's', 'o', 'm', 1, 'd', 3, '{{}}'),
            ('second', 'route-b', 'two-routes', 't', 's', 'o', 'm', 1, 'd', 4, NULL);
        INSERT INTO @ScimFdoTransfers
            (OperationId, Tenant, Source, Owner, Mapping, Generation, ResourceId, Envelope, Revision)
        VALUES
            ('one-route', 't', 's', 'o', 'm', 1, 'd', 'voucher', 4),
            ('two-routes', 't', 's', 'o', 'm', 1, 'd', 'voucher', 4),
            ('no-route', 't', 's', 'o', 'm', 1, 'd', 'voucher', 4),
            ('erased', 't', 's', 'o', 'm', 1, 'd', NULL, 4);
        INSERT INTO @ScimAsyncOperations (TransactionId, Accepted) VALUES ('waiting', 1);
        INSERT INTO @ScimIdempotencyKeys (StorageKey, ExpiresUtcTicks) VALUES ('held', 1);
        """;

    private const string MigratedRows = """
        SELECT CONCAT('message ', Id, ' ', PayloadState) AS Value FROM @ScimDeliveryMessages
        UNION ALL
        SELECT CONCAT_WS(' ', 'transfer', OperationId, COALESCE(Pipeline, '-'),
            IF(Envelope IS NULL, 'erased', 'kept'), COALESCE(ErasureReason, '-'), Revision)
        FROM @ScimFdoTransfers
        UNION ALL
        SELECT CONCAT_WS(' ', 'operation', TransactionId, Attempts, NextAttempt) FROM @ScimAsyncOperations
        UNION ALL
        SELECT CONCAT('key ', StorageKey, ' [', Claim, ']') FROM @ScimIdempotencyKeys
        """;

    private const string Schema = """
        SELECT CONCAT_WS(' ', TABLE_NAME, COLUMN_NAME, COLUMN_TYPE, COLLATION_NAME, IS_NULLABLE,
            COALESCE(COLUMN_DEFAULT, 'no default')) AS Value
        FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME <> '__EFMigrationsHistory'
        UNION ALL
        SELECT CONCAT_WS(' ', TABLE_NAME, INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME, NON_UNIQUE)
        FROM information_schema.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME <> '__EFMigrationsHistory'
        """;

    private readonly MySqlServer _server;

    public SampleMigrationTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("accounts")]
    public async Task MigrateAsync_RowsOfTheFirstBuild_FillsTheNewColumnsAndErasesUnassignedVouchers(
        string sample
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateMariaDbDatabase("migration_rows_" + sample);
        await database.StartAsync(cancellationToken);
        await using var db = CreateContext(sample, database.GetConnectionString());
        await db
            .GetService<IMigrator>()
            .MigrateAsync(
                db
                    .Database
                    .GetMigrations()
                    .First(),
                cancellationToken);

        await db.Database.OpenConnectionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET SESSION sql_mode = ''", cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ForSample(FirstBuildRows, sample), cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET SESSION sql_mode = @@GLOBAL.sql_mode", cancellationToken);

        // Act
        await db.Database.MigrateAsync(cancellationToken);

        // Assert
        var rows = await db
            .Database
            .SqlQueryRaw<string>(ForSample(MigratedRows, sample))
            .ToArrayAsync(cancellationToken);

        Assert.Equal(
            [
                "key held []",
                "message first 1",
                "message removed 0",
                "message second 0",
                "message stored 1",
                "operation waiting 0 0",
                "transfer erased - erased - 4",
                "transfer no-route - erased transfer-unassigned 5",
                "transfer one-route route-a kept - 4",
                "transfer two-routes - erased transfer-unassigned 5",
            ],
            rows.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("accounts")]
    public async Task MigrateAsync_EmptyDatabase_CreatesTheSchemaOfTheModel(
        string sample
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var migrated = _server.CreateMariaDbDatabase("migration_empty_" + sample);
        await using var created = _server.CreateMariaDbDatabase("migration_model_" + sample);
        await migrated.StartAsync(cancellationToken);
        await created.StartAsync(cancellationToken);
        await using var upgraded = CreateContext(sample, migrated.GetConnectionString());
        await using var current = CreateContext(sample, created.GetConnectionString());
        await current.Database.EnsureCreatedAsync(cancellationToken);

        // Act
        await upgraded.Database.MigrateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            await ReadSchemaAsync(current, cancellationToken),
            await ReadSchemaAsync(upgraded, cancellationToken));
    }

    private static async Task<string[]> ReadSchemaAsync(
        DbContext db,
        CancellationToken cancellationToken
    )
    {
        var lines = await db
            .Database
            .SqlQueryRaw<string>(Schema)
            .ToArrayAsync(cancellationToken);

        return lines
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string ForSample(
        string sql,
        string sample
    ) => sql.Replace("@Scim", Prefix(sample) + "Scim", StringComparison.Ordinal);

    private static string Prefix(
        string sample
    ) => sample == "reference"
        ? "Reference_"
        : AccountQuickstart.TablePrefix;

    private DbContext CreateContext(
        string sample,
        string connection
    )
    {
        if (sample == "reference")
        {
            var reference = new DbContextOptionsBuilder<ReferenceContext>();
            reference.UseScimMySql(connection, Prefix(sample), _server.Version);

            return new ReferenceContext(reference.Options);
        }

        var accounts = new DbContextOptionsBuilder<AccountContext>();
        accounts.UseScimMySql(connection, Prefix(sample), _server.Version);

        return new AccountContext(accounts.Options);
    }
}
