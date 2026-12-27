using System.Reflection;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

/// <summary>
/// The SCIM model binds to the level EF generates SQL for; needs no server, because a model is built from options.
/// </summary>
public sealed class SqlServerEfTargetTests
{
    private const string Annotation = "Doka.Scim:SqlServerEfLevel";
    private const string Connection = "Server=127.0.0.1,1;Database=design;Integrated Security=true;Connect Timeout=1";
    private const string EngineKey = "EngineType";
    private const string LevelKey = "SqlServerCompatibilityLevel";

    private const string Unknown =
        "EF does not report which SQL Server compatibility level it generates SQL for, so the SCIM model "
        + "cannot be bound to it. Use an EF Core version and a database engine the SCIM adapter supports.";

    // WHY: EF documents no key of its debug information, so each entry stands for one way a release could change it.
    public static TheoryData<string, string?> UnusableDiagnostics => new()
    {
        { EngineKey, null },
        { EngineKey, "AzureSql" },
        { LevelKey, null },
        { LevelKey, string.Empty },
        { LevelKey, "Level160" },
    };

    [Theory]
    [MemberData(nameof(UnusableDiagnostics))]
    public void Model_EfReportsNoUsableLevel_RefusesToBuild(
        string key,
        string? value
    )
    {
        // Arrange
        var options = Uncached()
            .UseScimSqlServer(Connection, "App_", 160);

        Report(options.Options, key, value);
        using var context = new DbContext(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            Unknown,
            Assert.IsAssignableFrom<InvalidOperationException>(error)
                .Message);
    }

    [Theory]
    [MemberData(nameof(UnusableDiagnostics))]
    public void Model_SuppliedToAContextWithoutAUsableLevel_IsRefused(
        string key,
        string? value
    )
    {
        // Arrange
        using var source = new DbContext(
            Uncached()
                .UseScimSqlServer(Connection, "App_", 160)
                .Options);

        var options = Uncached()
            .UseScimSqlServer(Connection, "App_", 160)
            .UseModel(source.Model);

        Report(options.Options, key, value);
        using var context = new DbContext(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            Unknown,
            Assert.IsAssignableFrom<InvalidOperationException>(error)
                .Message);
    }

    [Theory]
    [MemberData(nameof(UnusableDiagnostics))]
    public void UseScimSqlServer_HostWithoutAUsableLevel_RefusesToGuessOne(
        string key,
        string? value
    )
    {
        // Arrange
        var host = Uncached()
            .UseSqlServer(Connection, sql => sql.UseCompatibilityLevel(160));

        Report(host.Options, key, value);

        // Act
        var error = Record.Exception(() => host.UseScimSqlServer(Connection));

        // Assert
        Assert.Equal(
            "The existing SQL Server EF compatibility level is unavailable or outside the SCIM matrix.",
            Assert.IsAssignableFrom<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public void UseScimSqlServer_HostOnAzureSql_RefusesToGuessALevel()
    {
        // Arrange
        var host = Uncached()
            .UseAzureSql(Connection);

        // Act
        var error = Record.Exception(() => host.UseScimSqlServer(Connection));

        // Assert
        Assert.Equal(
            "The existing SQL Server EF compatibility level is unavailable or outside the SCIM matrix.",
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public async Task ReadScimSqlServerCompatibilityAsync_EfReportsNoUsableLevel_ReportsTheLevelAsUnknown()
    {
        // Arrange
        var options = Uncached()
            .UseScimSqlServer(Connection, "App_", 160);

        Report(options.Options, LevelKey, null);
        await using var context = new DbContext(options.Options);

        // Act
        var result = await context.ReadScimSqlServerCompatibilityAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new ScimSqlServerCompatibility(null, null, null, null) { Failure = result.Failure }, result);
        Assert.Null(result.IsWithinMatrix);
        Assert.Equal(Unknown, result.Failure?.Message);
    }

    [Fact]
    public async Task ReadScimSqlServerCompatibilityAsync_LevelChangedAfterTheScimRegistration_ReportsTheRefusal()
    {
        // Arrange
        var options = Uncached()
            .UseScimSqlServer(Connection, "App_", 150);

        options.UseSqlServer(Connection, sql => sql.UseCompatibilityLevel(170));
        await using var context = new DbContext(options.Options);

        // Act
        var result = await context.ReadScimSqlServerCompatibilityAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(170, result.EfLevel);
        Assert.Null(result.IsWithinMatrix);
        Assert.Contains("level 150, but EF generates SQL for level 170", result.Failure?.Message);
    }

    [Fact]
    public async Task ReadScimSqlServerCompatibilityAsync_InvalidHostModel_ThrowsTheModelError()
    {
        // Arrange
        await using var context = new InvalidModelContext(
            Uncached()
                .UseScimSqlServer(Connection, "App_", 160)
                .Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = await Record.ExceptionAsync(() => context.ReadScimSqlServerCompatibilityAsync(
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            InvalidModelContext.Reason,
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Model_LevelChangedAfterTheScimRegistration_RefusesToBuild(
        bool registersScimAgain
    )
    {
        // Arrange
        var options = Uncached()
            .UseScimSqlServer(Connection, "App_", 150);

        options.UseSqlServer(
            Connection,
            sql =>
            {
                sql.UseCompatibilityLevel(170);
                if (registersScimAgain)
                {
                    sql.UseScim();
                }
            });

        using var context = new DbContext(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            "The SCIM adapter was configured for SQL Server compatibility level 150, but EF generates SQL for level "
            + "170. Pass the level EF shall use to the SCIM adapter.",
            Assert.IsAssignableFrom<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public void Model_LevelChangedAfterTheScimRegistration_IsRefusedNextToAValidContext()
    {
        // Arrange
        using var valid = new DbContext(
            new DbContextOptionsBuilder().UseScimSqlServer(Connection, "Shared_", 170)
                .Options);

        _ = valid.Model;
        var options = new DbContextOptionsBuilder().UseScimSqlServer(Connection, "Shared_", 150);
        options.UseSqlServer(Connection, sql => sql.UseCompatibilityLevel(170));
        using var changed = new DbContext(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => changed.Model);

        // Assert
        Assert.Contains(
            "level 150, but EF generates SQL for level 170",
            Assert.IsAssignableFrom<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Model_SuppliedToAContextWithALaterLevelChange_IsRefused()
    {
        // Arrange
        using var source = new DbContext(
            Uncached()
                .UseScimSqlServer(Connection, "App_", 170)
                .Options);

        using var connection = new SqlConnection(Connection);
        var options = Uncached()
            .UseScimSqlServerConnection(connection, "App_", 150)
            .UseModel(source.Model);

        options.UseSqlServer(connection, sql => sql.UseCompatibilityLevel(170));
        using var context = new DbContext(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        Assert.Contains(
            "level 150, but EF generates SQL for level 170",
            Assert.IsAssignableFrom<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(160)]
    [InlineData(170)]
    public void Model_LevelOfTheProviderCallback_BindsTheModelToThatLevel(
        int level
    )
    {
        // Arrange
        // WHY: The host may choose the level after UseScim() in the same callback.
        using var context = new DbContext(
            Uncached()
                .UseSqlServer(
                    Connection,
                    sql => sql
                        .UseScim()
                        .UseCompatibilityLevel(level))
                .UseScimStore("App_")
                .Options);

        // Act
        var model = context.Model;

        // Assert
        Assert.Equal(
            level,
            model.FindAnnotation(Annotation)
                ?.Value);
    }

    [Fact]
    public void Model_LevelPassedToTheScimAdapterAgain_BindsTheModelToTheNewLevel()
    {
        // Arrange
        var options = Uncached()
            .UseScimSqlServer(Connection, "App_", 150);

        options.UseSqlServer(Connection, sql => sql.UseCompatibilityLevel(170));
        options.UseScimSqlServer(Connection, "App_");
        using var context = new DbContext(options.Options);

        // Act
        var model = context.Model;

        // Assert
        Assert.Equal(
            170,
            model.FindAnnotation(Annotation)
                ?.Value);
    }

    private static DbContextOptionsBuilder Uncached()
        => new DbContextOptionsBuilder().EnableServiceProviderCaching(false);

    /// <summary>
    ///     Lets EF report one entry of its debug information differently, or not at all for a null value.
    /// </summary>
    private static void Report(
        DbContextOptions options,
        string key,
        string? value
    )
    {
        var provider = options.Extensions.Single(extension => extension.Info.IsDatabaseProvider);

        // WHY: Only the options type of the provider itself registers the SQL Server services, and it has no public
        // way to change its description, so the test replaces the description it caches.
        var description = provider
            .GetType()
            .GetField("_info", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(description);
        description.SetValue(provider, new ChangedInfo(provider.Info, key, value));
    }

    private sealed class InvalidModelContext : DbContext
    {
        internal const string Reason = "The host model is invalid.";

        public InvalidModelContext(
            DbContextOptions options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => throw new InvalidOperationException(Reason);
    }

    private sealed class ChangedInfo : DbContextOptionsExtensionInfo
    {
        private readonly DbContextOptionsExtensionInfo _inner;
        private readonly string _key;
        private readonly string? _value;

        public ChangedInfo(
            DbContextOptionsExtensionInfo inner,
            string key,
            string? value
        ) : base(inner.Extension)
        {
            _inner = inner;
            _key = key;
            _value = value;
        }

        public override bool IsDatabaseProvider => true;

        public override string LogFragment => _inner.LogFragment;

        public override int GetServiceProviderHashCode() => _inner.GetServiceProviderHashCode();

        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => ReferenceEquals(this, other);

        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        )
        {
            _inner.PopulateDebugInfo(debugInfo);
            if (_value is null)
            {
                debugInfo.Remove(_key);
            }
            else
            {
                debugInfo[_key] = _value;
            }
        }
    }
}
