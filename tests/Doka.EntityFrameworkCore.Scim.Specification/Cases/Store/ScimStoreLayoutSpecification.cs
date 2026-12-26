namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The store on tables a host has renamed, and the diagnosis of names an engine cannot hold.</summary>
public abstract class ScimStoreLayoutSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimStoreLayoutSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task Store_TablesRenamedByTheHost_WritesLocksSearchesAndPagesOnThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ScimStoreLayoutLab.RunAsync<RenamedHost>(
            database,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_PrefixThatFillsTheLongestTableName_IsAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await CreateAsync(databaseLevel, efLevel);
        await using var db = CreateHost(database, new string('p', RemainingLength(database)));

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_PrefixOneCharacterOverTheEngineLimit_ThrowsNamingTheLimit(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await CreateAsync(databaseLevel, efLevel);
        await using var db = CreateHost(database, new string('p', RemainingLength(database) + 1));

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        Assert.Contains(
            "exceeds the engine limit",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task Model_TableNameOfAHostTable_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = new DbContextOptionsBuilder<OccupiedHost>();
        database
            .UseHost(options)
            .UseScimStore("Taken_");

        await using var db = new OccupiedHost(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    private Task<ScimTestDatabase> CreateAsync(
        int databaseLevel,
        int efLevel
    ) => Server.CreateAsync(databaseLevel, efLevel, TestContext.Current.CancellationToken);

    /// <summary>Returns the length the engine leaves for a prefix before the longest SCIM table name.</summary>
    private static int RemainingLength(
        ScimTestDatabase database
    )
    {
        using var db = CreateHost(database, string.Empty);

        return db.Model.GetMaxIdentifierLength()
            - db
                .Model
                .GetEntityTypes()
                .Max(entity => entity.GetTableName()
                        ?.Length
                    ?? 0);
    }

    private static PlainHost CreateHost(
        ScimTestDatabase database,
        string prefix
    )
    {
        var options = new DbContextOptionsBuilder<PlainHost>();
        database
            .UseHost(options)
            .UseScimStore(prefix);

        return new PlainHost(options.Options);
    }

    private sealed class PlainHost : DbContext
    {
        public PlainHost(
            DbContextOptions<PlainHost> options
        ) : base(options) { }
    }

    private sealed class RenamedHost : DbContext
    {
        public RenamedHost(
            DbContextOptions<RenamedHost> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ScimStoreLayoutLab.RenameTables(modelBuilder);
    }

    private sealed class HostTable
    {
        // WHY: Entity Framework reads and writes the key through its conventions.
        [UsedImplicitly]
        public int Id { get; set; }
    }

    private sealed class OccupiedHost : DbContext
    {
        public OccupiedHost(
            DbContextOptions<OccupiedHost> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<HostTable>()
            .ToTable("Taken_ScimUsers");
    }
}
