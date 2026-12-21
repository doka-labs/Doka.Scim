namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimTableNameCaseTests
{
    [Fact]
    public void Model_PrefixCaseInsensitivelyEqualToAHostTable_ThrowsBecauseTheTableNamesConflict()
    {
        // Arrange
        using var connection = OpenConnection();
        using var db = new CaseSensitiveHost(Options(connection, "Demo_"));

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = db.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void EnsureCreated_PrefixDifferingOnlyInNonAsciiCase_CreatesTheProviderAndTheHostTable()
    {
        // Arrange
        using var connection = OpenConnection();
        using var db = new CaseSensitiveHost(Options(connection, "\u00c4_"));

        // Act
        var created = db.Database.EnsureCreated();

        // Assert
        Assert.True(created);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE name IN ($provider, $host)";
        command.Parameters.AddWithValue("$provider", "\u00c4_ScimUsers");
        command.Parameters.AddWithValue("$host", "\u00e4_ScimUsers");
        Assert.Equal(2L, command.ExecuteScalar());
    }

    private static DbContextOptions<CaseSensitiveHost> Options(
        SqliteConnection connection,
        string prefix
    ) => new DbContextOptionsBuilder<CaseSensitiveHost>()
        .UseSqlite(connection, provider => provider.UseScim())
        .UseScimStore(prefix)
        .Options;

    private static SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        return connection;
    }

    private sealed class CaseSensitiveHost : DbContext
    {
        public CaseSensitiveHost(
            DbContextOptions<CaseSensitiveHost> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<HostUser>()
                .ToTable("dEMO_sCIMuSERS");

            modelBuilder.Entity(
                "LocalAlias",
                entity =>
                {
                    entity.Property<int>("Id");
                    entity.HasKey("Id");
                    entity.ToTable("\u00e4_ScimUsers");
                });
        }
    }

    private sealed class HostUser
    {
        public int Id { get; init; }
    }
}
