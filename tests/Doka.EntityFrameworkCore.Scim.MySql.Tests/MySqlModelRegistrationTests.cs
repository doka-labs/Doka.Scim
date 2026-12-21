namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlModelRegistrationTests
{
    private static readonly Dictionary<string, MySqlServerVersion> s_registrationVersions = new(StringComparer.Ordinal)
    {
        ["mariadb"] = MySqlServerVersion.MariaDb(new Version(12, 3)),
        ["mysql"] = MySqlServerVersion.MySql(new Version(9, 7)),
    };

    [Theory]
    [InlineData(true, "PrImArY")]
    [InlineData(false, "PRIMARY")]
    [InlineData(true, "ix_ending ")]
    [InlineData(false, "ix_ending ")]
    public void Model_SecondaryIndexNameTheMySqlFamilyReserves_IsRejected(
        bool mariaDb,
        string indexName
    )
    {
        // Arrange
        using var db = new IndexNameContext(IndexNameOptions(mariaDb), indexName);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => db.Model);

        // Assert
        Assert.Contains(
            "SCIM database identifier",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "with space")]
    [InlineData(false, "with space")]
    [InlineData(true, "PRIMARY_suffix")]
    [InlineData(false, "PRIMARY_suffix")]
    public void GenerateCreateScript_SecondaryIndexNameTheMySqlFamilyAccepts_UsesTheName(
        bool mariaDb,
        string indexName
    )
    {
        // Arrange
        using var db = new IndexNameContext(IndexNameOptions(mariaDb), indexName);

        // Act
        var script = db.Database.GenerateCreateScript();

        // Assert
        Assert.Contains($"`{indexName}`", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mariadb", true, ScimRepeatedProviderRegistration.Prefix + "ScimUsers")]
    [InlineData("mariadb", false, null)]
    [InlineData("mysql", true, ScimRepeatedProviderRegistration.Prefix + "ScimUsers")]
    [InlineData("mysql", false, null)]
    public void ApplyServices_ProviderRegisteredAgain_KeepsTheConfiguredRuntimeAndDesignModels(
        string engine,
        bool withScim,
        string? expected
    )
    {
        // Arrange
        var registration = new ScimRepeatedProviderRegistration(
            options => options.UseMySql("Server=localhost", s_registrationVersions[engine], mysql => mysql.UseScim()),
            withScim);

        // Act
        using var models = registration.RegisterAgain();

        // Assert
        Assert.Equal(expected, models.RuntimeUserTable);
        Assert.Equal(expected, models.DesignTimeUserTable);
    }

    private static DbContextOptions IndexNameOptions(
        bool mariaDb
    )
    {
        var version = mariaDb
            ? MySqlServerVersion.MariaDb(new Version(12, 3))
            : MySqlServerVersion.MySql(new Version(9, 7));

        return new DbContextOptionsBuilder()
            .UseMySql("Server=localhost", version, provider => provider.UseScim())
            .UseScimStore("App_")
            .EnableServiceProviderCaching(false)
            .Options;
    }

    private sealed class IndexNameContext : DbContext
    {
        private readonly string _indexName;

        public IndexNameContext(
            DbContextOptions options,
            string indexName
        ) : base(options)
        {
            _indexName = indexName;
        }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<ScimUser>()
            .HasIndex(row => row.UserNameBucket)
            .HasDatabaseName(_indexName);
    }
}
