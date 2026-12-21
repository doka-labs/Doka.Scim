using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// Creates the tables of a context once per schema signature on a database of the pool and claims them again on a
/// later lease, where they are already present and empty.
/// </summary>
/// <remarks>
/// The creator of the provider is internal and sealed, so this one derives from the relational base, which creates
/// the tables through the migration SQL generator of the provider. Outside the pool it behaves like the base.
/// </remarks>
[UsedImplicitly]
internal sealed class PooledMySqlDatabaseCreator : RelationalDatabaseCreator
{
    public PooledMySqlDatabaseCreator(
        RelationalDatabaseCreatorDependencies dependencies
    ) : base(dependencies) { }

    private string Database => Dependencies.Connection.DbConnection.Database;

    public override bool Exists() => ExistsAsync()
        .GetAwaiter()
        .GetResult();

    public override async Task<bool> ExistsAsync(
        CancellationToken cancellationToken = default
    )
    {
        await using var connection = await AdminAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = @db";
        command.Parameters.AddWithValue("@db", Database);

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) != 0;
    }

    public override bool HasTables() => HasTablesAsync()
        .GetAwaiter()
        .GetResult();

    public override async Task<bool> HasTablesAsync(
        CancellationToken cancellationToken = default
    )
    {
        await using var connection = await AdminAsync(cancellationToken);

        return (await MySqlDatabasePool.TablesAsync(connection, Database)).Count != 0;
    }

    public override void Create() => CreateAsync()
        .GetAwaiter()
        .GetResult();

    public override async Task CreateAsync(
        CancellationToken cancellationToken = default
    )
    {
        await using var connection = await AdminAsync(cancellationToken);
        await MySqlDatabasePool.ExecuteAsync(connection, $"CREATE DATABASE {MySqlDatabasePool.Quote(Database)}");
    }

    public override void Delete() => DeleteAsync()
        .GetAwaiter()
        .GetResult();

    public override async Task DeleteAsync(
        CancellationToken cancellationToken = default
    )
    {
        await using var connection = await AdminAsync(cancellationToken);
        await MySqlDatabasePool.ExecuteAsync(connection, $"DROP DATABASE {MySqlDatabasePool.Quote(Database)}");
    }

    public override bool EnsureCreated() => EnsureCreatedAsync()
        .GetAwaiter()
        .GetResult();

    public override async Task<bool> EnsureCreatedAsync(
        CancellationToken cancellationToken = default
    )
    {
        if (MySqlDatabasePool.Find(Database) is not { } lease)
        {
            return await base.EnsureCreatedAsync(cancellationToken);
        }

        await lease.Gate.WaitAsync(cancellationToken);
        try
        {
            // WHY: EnsureCreated creates nothing once the database has tables; on a pooled database that holds for
            // tables this case created or claimed, and for tables the case added without a context.
            if (lease.Touched
                || await HasForeignTablesAsync(lease, cancellationToken))
            {
                return false;
            }

            await ApplyAsync(lease, cancellationToken);

            return true;
        }
        finally
        {
            lease.Gate.Release();
        }
    }

    public override void CreateTables() => CreateTablesAsync()
        .GetAwaiter()
        .GetResult();

    public override async Task CreateTablesAsync(
        CancellationToken cancellationToken = default
    )
    {
        if (MySqlDatabasePool.Find(Database) is not { } lease)
        {
            await base.CreateTablesAsync(cancellationToken);
            return;
        }

        await lease.Gate.WaitAsync(cancellationToken);
        try
        {
            await ApplyAsync(lease, cancellationToken);
        }
        finally
        {
            lease.Gate.Release();
        }
    }

    /// <summary>
    /// Claims the tables of this schema signature when an earlier case created them, and otherwise drops the
    /// unclaimed inherited tables and creates the tables of the signature.
    /// </summary>
    private async Task ApplyAsync(
        MySqlDatabaseLease lease,
        CancellationToken cancellationToken
    )
    {
        var signature = Signature();
        lease.Touched = true;
        await using var connection = await AdminAsync(cancellationToken);
        if (lease.Tables.ContainsKey(signature)
            && lease.Used.Add(signature))
        {
            // WHY: The pool empties every table, including the rows the model seeds when it creates its tables.
            await Dependencies.MigrationCommandExecutor.ExecuteNonQueryAsync(
                GetCreateTablesCommands()
                    .Where(command => command
                        .CommandText
                        .TrimStart()
                        .StartsWith("INSERT", StringComparison.OrdinalIgnoreCase))
                    .ToArray(),
                Dependencies.Connection,
                cancellationToken);

            lease.Fingerprint = await MySqlDatabasePool.FingerprintAsync(connection, lease.Name);
            return;
        }

        var stale = lease
            .Tables
            .Where(entry => !lease.Used.Contains(entry.Key))
            .ToArray();

        if (stale.Length != 0)
        {
            await MySqlDatabasePool.ExecuteAsync(
                connection,
                "SET FOREIGN_KEY_CHECKS = 0; DROP TABLE "
                + string.Join(
                    ", ",
                    stale
                        .SelectMany(entry => entry.Value)
                        .Select(table => MySqlDatabasePool.Quote(lease.Name) + "." + MySqlDatabasePool.Quote(table)))
                + "; SET FOREIGN_KEY_CHECKS = 1;");

            foreach (var (key, _) in stale)
            {
                lease.Tables.Remove(key);
            }
        }

        var before = await MySqlDatabasePool.TablesAsync(connection, lease.Name);
        await base.CreateTablesAsync(cancellationToken);
        var after = await MySqlDatabasePool.TablesAsync(connection, lease.Name);
        after.ExceptWith(before);
        lease.Tables[signature] = after
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        lease.Used.Add(signature);
        lease.Fingerprint = await MySqlDatabasePool.FingerprintAsync(connection, lease.Name);
    }

    private async Task<bool> HasForeignTablesAsync(
        MySqlDatabaseLease lease,
        CancellationToken cancellationToken
    )
    {
        await using var connection = await AdminAsync(cancellationToken);
        var tables = await MySqlDatabasePool.TablesAsync(connection, lease.Name);
        tables.ExceptWith(lease.Tables.Values.SelectMany(names => names));

        return tables.Count != 0;
    }

    private string Signature() => Convert.ToHexString(
        SHA256.HashData(
            Encoding.UTF8.GetBytes(
                string.Join(
                    "\n",
                    GetCreateTablesCommands()
                        .Select(command => command.CommandText)))));

    private async Task<MySqlConnection> AdminAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: An opened connection no longer reports its password, so the lease keeps the administration string.
        var connection = new MySqlConnection(
            MySqlDatabasePool.Find(Database)
                ?.AdminConnection
            ?? throw new InvalidOperationException("The pooled creator serves only leased databases."));

        await connection.OpenAsync(cancellationToken);

        return connection;
    }
}

/// <summary>
/// Registers the pooled creator through the options. It reaches both a provider Entity Framework builds and one a
/// case builds with <c>AddScimStoreServicesFromOptions</c>, where replacing a service through the options is not
/// allowed.
/// </summary>
internal sealed class PooledMySqlCreatorExtension : IDbContextOptionsExtension
{
    internal static readonly PooledMySqlCreatorExtension Instance = new();

    private PooledMySqlCreatorExtension()
    {
        Info = new ExtensionInfo(this);
    }

    public DbContextOptionsExtensionInfo Info { get; }

    public void ApplyServices(
        IServiceCollection services
    ) => services.Replace(ServiceDescriptor.Scoped<IRelationalDatabaseCreator, PooledMySqlDatabaseCreator>());

    public void Validate(
        IDbContextOptions options
    ) { }

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        public ExtensionInfo(
            IDbContextOptionsExtension extension
        ) : base(extension) { }

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "PooledMySqlCreator ";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ExtensionInfo;

        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        ) => debugInfo["PooledMySqlCreator"] = "1";
    }
}
