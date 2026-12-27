using Doka.Scim.Accounts;
using Doka.Scim.ReferenceHost;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>The migrations of the sample hosts on an empty database.</summary>
public sealed class SampleMigrationTests
{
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
        await using var migration = CreateContext(sample, migrated.GetConnectionString());
        await using var current = CreateContext(sample, created.GetConnectionString());
        await current.Database.EnsureCreatedAsync(cancellationToken);

        // Act
        await migration.Database.MigrateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            await ReadSchemaAsync(current, cancellationToken),
            await ReadSchemaAsync(migration, cancellationToken));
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
