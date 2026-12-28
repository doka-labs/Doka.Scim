using System.Reflection;
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Scaffolds, compiles and applies the migrations of a host with the SafeMigrations adapter on one test database, the
/// way <c>dotnet ef</c> and the application do.
/// </summary>
internal sealed class ScimMigrationLab
{
    /// <summary>The prefix of the SCIM tables.</summary>
    internal const string Prefix = "Org_";

    private readonly Assembly _application;
    private readonly ScimTestDatabase _database;
    private IMigrationsIdGenerator? _ids;

    /// <param name="database">The empty database.</param>
    /// <param name="application">The test application, whose build carries the design-time registration.</param>
    internal ScimMigrationLab(
        ScimTestDatabase database,
        Assembly application
    )
    {
        _database = database;
        _application = application;
    }

    /// <summary>Creates a context for one version of the host, on the migrations of a chain if given.</summary>
    internal ScimMigrationContext CreateContext(
        ScimMigrationStage stage,
        ScimMigrationChain? chain = null
    )
    {
        var options = new DbContextOptionsBuilder<ScimMigrationContext>();
        _ = stage == ScimMigrationStage.Host
            ? _database.UseHost(options)
            : _database.UseScim(options, Prefix);

        _database.UseSafeMigrations(options);
        if (chain is not null)
        {
            ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                RelationalOptionsExtension
                    .Extract(options.Options)
                    .WithMigrationsAssembly(chain.Assembly));
        }

        // WHY: Each version of the host has its own model, and EF Core would otherwise reuse the first one.
        options.EnableServiceProviderCaching(false);

        return new ScimMigrationContext(options.Options, stage);
    }

    /// <summary>Scaffolds the migration from the last version of a chain to a version of the host.</summary>
    internal ScimMigrationChain Scaffold(
        ScimMigrationStage stage,
        string name,
        ScimMigrationChain? previous = null
    )
    {
        using var context = CreateContext(stage, previous);
        var services = new ServiceCollection();
        services.AddDbContextDesignTimeServices(context);
        var provider = Assembly.Load(_database.ProviderName);
        var reference = Assert.IsType<DesignTimeProviderServicesAttribute>(
            provider.GetCustomAttribute<DesignTimeProviderServicesAttribute>());

        Configure(services, provider.GetType(reference.TypeName, throwOnError: true));
        services.AddEntityFrameworkDesignTimeServices();
        Configure(services, FindDesignServices(_application, _database.ProviderName));

        // WHY: One generator keeps the ids of migrations ordered that a case scaffolds within the same second.
        _ids ??= context.GetService<IMigrationsIdGenerator>();
        services.AddSingleton(_ids);
        using var root = services.BuildServiceProvider();
        var migration = root
            .GetRequiredService<IMigrationsScaffolder>()
            .ScaffoldMigration(name, "Doka.Generated", "Migrations", "C#");

        return new ScimMigrationChain(
            stage,
            [.. previous?.Ids ?? [], migration.MigrationId],
            [.. previous?.Sources ?? [], migration.MigrationCode, migration.MetadataCode],
            migration.SnapshotCode);
    }

    /// <summary>Applies the migrations of a chain up to its end or a given migration.</summary>
    internal async Task MigrateAsync(
        ScimMigrationChain chain,
        CancellationToken cancellationToken,
        string? target = null
    )
    {
        await using var context = CreateContext(chain.Stage, chain);
        await context
            .GetService<IMigrator>()
            .MigrateAsync(target, cancellationToken);
    }

    /// <summary>Analyzes the migrations of a chain the database does not have yet.</summary>
    internal async Task<SafeMigrationRunReport> AnalyzePendingAsync(
        ScimMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(chain.Stage, chain);

        return await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzePendingMigrationsAsync(context, new SafeMigrationRunOptions("scim-pending"), cancellationToken);
    }

    /// <summary>Analyzes single operations against the present schema.</summary>
    internal static Task<SafeMigrationRunReport> AnalyzeAsync(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations,
        CancellationToken cancellationToken
    ) => context
        .GetService<ISafeMigrationRunner>()
        .AnalyzeAsync(context, operations, new SafeMigrationRunOptions("scim-operations"), cancellationToken);

    /// <summary>
    /// Runs operations without the migration history, which would skip a migration that is already applied.
    /// </summary>
    internal static async Task ExecuteAsync(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations,
        CancellationToken cancellationToken
    )
    {
        var connection = context.GetService<IRelationalConnection>();
        foreach (var command in context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(operations, context.Model))
        {
            await command.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        }
    }

    /// <summary>Finds the design-time services the package registered in an application for a provider.</summary>
    internal static Type FindDesignServices(
        Assembly application,
        string provider
    ) => Assert.IsType<Type>(
        Type.GetType(
            Assert
                .Single(
                    application.GetCustomAttributes<DesignTimeServicesReferenceAttribute>(),
                    attribute => attribute.ForProvider == provider)
                .TypeName,
            throwOnError: true),
        exactMatch: false);

    private static void Configure(
        IServiceCollection services,
        Type? type
    ) => Assert
        .IsType<IDesignTimeServices>(
            Activator.CreateInstance(Assert.IsType<Type>(type, exactMatch: false)),
            exactMatch: false)
        .ConfigureDesignTimeServices(services);
}
