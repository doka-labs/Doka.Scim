namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteModelRegistrationTests
{
    [Theory]
    [InlineData("sqlite_")]
    [InlineData("SqLiTe_")]
    public void UseScimStore_ReservedSqliteTablePrefix_FailsDuringModelConstruction(
        string prefix
    )
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE TABLE \"{prefix}ScimUsers\" (Id INTEGER)";
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseSqlite(connection, provider => provider.UseScim())
                .UseScimStore(prefix)
                .Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var nativeFailure = Record.Exception(() => command.ExecuteNonQuery());

        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var diagnosticFailure = Record.Exception(() => _ = context.Model);

        // Assert
        var native = Assert.IsType<SqliteException>(nativeFailure);
        var diagnostic = Assert.IsType<InvalidOperationException>(diagnosticFailure);
        Assert.Equal(1, native.SqliteErrorCode);
        Assert.Contains("sqlite_", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UseScimStore_ReservedSqliteIndexName_FailsDuringModelConstruction()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Accounts (Id INTEGER)";
        command.ExecuteNonQuery();
        command.CommandText = "CREATE INDEX SQLITE_by_user ON Accounts (Id)";
        using var db = new ReservedIndexContext(
            new DbContextOptionsBuilder()
                .UseSqlite(connection, provider => provider.UseScim())
                .UseScimStore("App_")
                .Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var nativeFailure = Record.Exception(() => command.ExecuteNonQuery());

        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var diagnosticFailure = Record.Exception(() => _ = db.Model);

        // Assert
        var native = Assert.IsType<SqliteException>(nativeFailure);
        var diagnostic = Assert.IsType<InvalidOperationException>(diagnosticFailure);
        Assert.Equal(1, native.SqliteErrorCode);
        Assert.Contains("sqlite_", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SQLiteApp_")]
    [InlineData("\u017fqlite_")]
    public void EnsureCreated_SimilarSqliteTablePrefix_CreatesTheStoreWithThatPrefix(
        string prefix
    )
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new DbContext(
            new DbContextOptionsBuilder()
                .UseSqlite(connection, provider => provider.UseScim())
                .UseScimStore(prefix)
                .Options);

        // Act
        var created = db.Database.EnsureCreated();

        // Assert
        Assert.True(created);
        Assert.Equal(
            prefix + "ScimUsers",
            db
                .Model
                .FindEntityType(typeof(ScimUser))
                ?.GetTableName());
    }

    [Theory]
    [InlineData(true, ScimRepeatedProviderRegistration.Prefix + "ScimUsers")]
    [InlineData(false, null)]
    public void ApplyServices_ProviderRegisteredAgain_KeepsTheConfiguredRuntimeAndDesignModels(
        bool withScim,
        string? expected
    )
    {
        // Arrange
        var registration = new ScimRepeatedProviderRegistration(
            options => options.UseSqlite("Data Source=:memory:", provider => provider.UseScim()),
            withScim);

        // Act
        using var models = registration.RegisterAgain();

        // Assert
        Assert.Equal(expected, models.RuntimeUserTable);
        Assert.Equal(expected, models.DesignTimeUserTable);
    }

    private sealed class ReservedIndexContext : DbContext
    {
        public ReservedIndexContext(
            DbContextOptions options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<ScimUser>()
            .HasIndex(row => row.UserNameBucket)
            .HasDatabaseName("SQLITE_by_user");
    }
}
