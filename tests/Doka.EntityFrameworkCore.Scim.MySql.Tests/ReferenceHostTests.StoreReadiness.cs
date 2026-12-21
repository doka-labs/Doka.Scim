using Doka.Scim.ReferenceHost;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    [Fact]
    public async Task DiagnoseStore_UnreachableDatabase_ReportsUncheckedMigrations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The reference host accepts a MariaDB version setting only, so it cannot be configured for MySQL.
        await using var container = _server.CreateMariaDbDatabase("store_readiness_unreachable");
        await container.StartAsync(cancellationToken);
        var unavailable = new DbConnectionStringBuilder
        {
            ConnectionString = container.GetConnectionString(),
            ["Database"] = "missing_scim_database",
        };

        // Act
        var diagnosis = await DiagnoseStoreAsync(unavailable.ConnectionString, cancellationToken);

        // Assert
        AssertDiagnosis(diagnosis, 1, false, "Unchecked", null, null);
    }

    [Fact]
    public async Task DiagnoseStore_EmptyDatabase_ReportsEveryMigrationPendingWithoutApplyingOne()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The reference host accepts a MariaDB version setting only, so it cannot be configured for MySQL.
        await using var container = _server.CreateMariaDbDatabase("store_readiness_pending");
        await container.StartAsync(cancellationToken);
        var connection = container.GetConnectionString();
        await using var db = CreateReferenceContext(connection);
        var required = db
            .Database
            .GetMigrations()
            .Count();

        // Act
        var diagnosis = await DiagnoseStoreAsync(connection, cancellationToken);

        // Assert
        Assert.True(required > 0);
        AssertDiagnosis(diagnosis, 1, true, "Pending", required, 0);
        Assert.Empty(await db.Database.GetAppliedMigrationsAsync(cancellationToken));
    }

    [Fact]
    public async Task DiagnoseStore_MigratedDatabase_ReportsCurrentMigrations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The reference host accepts a MariaDB version setting only, so it cannot be configured for MySQL.
        await using var container = _server.CreateMariaDbDatabase("store_readiness_current");
        await container.StartAsync(cancellationToken);
        var connection = container.GetConnectionString();
        await using var db = CreateReferenceContext(connection);
        await db.Database.MigrateAsync(cancellationToken);

        // Act
        var diagnosis = await DiagnoseStoreAsync(connection, cancellationToken);

        // Assert
        AssertDiagnosis(diagnosis, 0, true, "Current", 0, 0);
    }

    [Fact]
    public async Task DiagnoseStore_UnknownHistoryRow_ReportsUnrecognizedHistoryWithoutRemovingTheRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The reference host accepts a MariaDB version setting only, so it cannot be configured for MySQL.
        await using var container = _server.CreateMariaDbDatabase("store_readiness_unrecognized");
        await container.StartAsync(cancellationToken);
        var connection = container.GetConnectionString();
        await using var db = CreateReferenceContext(connection);
        var required = db
            .Database
            .GetMigrations()
            .Count();

        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) "
            + "VALUES ('20990101000000_Future', '10.0.0')",
            cancellationToken);

        // Act
        var diagnosis = await DiagnoseStoreAsync(connection, cancellationToken);

        // Assert
        AssertDiagnosis(diagnosis, 1, true, "UnrecognizedHistory", 0, 1);
        Assert.Equal(required + 1, (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Count());
    }

    [Fact]
    public async Task DiagnoseStore_UnreadableHistory_ReportsUnreadableHistory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The reference host accepts a MariaDB version setting only, so it cannot be configured for MySQL.
        await using var container = _server.CreateMariaDbDatabase("store_readiness_unreadable");
        await container.StartAsync(cancellationToken);
        var connection = container.GetConnectionString();
        await using var db = CreateReferenceContext(connection);
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) "
            + "VALUES ('20990101000000_Future', '10.0.0')",
            cancellationToken);

        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE __EFMigrationsHistory RENAME COLUMN MigrationId TO UnreadableId",
            cancellationToken);

        // Act
        var diagnosis = await DiagnoseStoreAsync(connection, cancellationToken);

        // Assert
        AssertDiagnosis(diagnosis, 1, true, "UnreadableHistory", null, null);
    }

    private async Task<StoreDiagnosis> DiagnoseStoreAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment =
            {
                ["ConnectionStrings__Scim"] = target,
                ["Scim__MariaDbVersion"] = _server.Tag,
            },
            ArgumentList =
            {
                typeof(ReferenceHostApplication).Assembly.Location,
                "diagnose-store",
            },
        };

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("The reference host command did not start.");

        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return new StoreDiagnosis(process.ExitCode, await errors, await output);
    }

    private static void AssertDiagnosis(
        StoreDiagnosis diagnosis,
        int exit,
        bool reachable,
        string state,
        int? missing,
        int? unexpected
    )
    {
        Assert.Empty(diagnosis.Errors);
        Assert.Equal(exit, diagnosis.ExitCode);
        using var result = JsonDocument.Parse(diagnosis.Output);
        var json = result.RootElement;
        Assert.Equal(
            reachable,
            json
                .GetProperty("reachable")
                .GetBoolean());

        Assert.Equal(
            state,
            json
                .GetProperty("migrations")
                .GetString());

        Assert.Equal(
            missing,
            json
                .GetProperty("missing")
                .Deserialize<int?>());

        Assert.Equal(
            unexpected,
            json
                .GetProperty("unexpected")
                .Deserialize<int?>());
    }

    private sealed record StoreDiagnosis(
        int ExitCode,
        string Errors,
        string Output
    );
}
