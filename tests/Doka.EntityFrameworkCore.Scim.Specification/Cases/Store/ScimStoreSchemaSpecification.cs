namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The store in a database schema of the host, for the engines whose databases contain schemas.</summary>
public abstract class ScimStoreSchemaSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimStoreSchemaSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task Store_DefaultSchemaOfTheHost_WritesLocksSearchesAndPagesInIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ScimStoreLayoutLab.RunAsync<SchemaHost>(
            database,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task Store_TablesRenamedInASchemaOfTheHost_WritesLocksSearchesAndPagesOnThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ScimStoreLayoutLab.RunAsync<RenamedSchemaHost>(
            database,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    private sealed class SchemaHost : DbContext
    {
        public SchemaHost(
            DbContextOptions<SchemaHost> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder.HasDefaultSchema("identity");
    }

    private sealed class RenamedSchemaHost : DbContext
    {
        public RenamedSchemaHost(
            DbContextOptions<RenamedSchemaHost> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder.HasDefaultSchema("identity store");
            ScimStoreLayoutLab.RenameTables(modelBuilder);
        }
    }
}
