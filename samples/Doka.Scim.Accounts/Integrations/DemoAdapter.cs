namespace Doka.Scim.Accounts.Integrations;

/// <summary>Configures the contexts of the directory examples for one database engine.</summary>
internal static class DemoAdapter
{
    /// <summary>The environment variable with the engine of the examples. They run on MariaDB without it.</summary>
    internal const string Setting = "SCIM_DEMO_ENGINE";

    // WHY: This level is the one EF generates SQL for. The compatibility level of the database is set on the server
    // and can be higher.
    private const int EfCompatibilityLevel = 150;

    private static readonly MySqlServerVersion s_mySql = MySqlServerVersion.MySql(new Version(9, 7));
    private static readonly Version s_postgreSql = new(18, 0);

    /// <summary>Gets the configured engine.</summary>
    internal static DemoEngine Engine => Read(Environment.GetEnvironmentVariable(Setting));

    internal static DemoEngine Read(
        string? setting
    ) => setting switch
    {
        null or "" or "mariadb" => DemoEngine.MariaDb,
        "mysql" => DemoEngine.MySql,
        "postgresql" => DemoEngine.PostgreSql,
        "sqlserver" => DemoEngine.SqlServer,
        "sqlite" => DemoEngine.Sqlite,
        _ => throw new InvalidOperationException(
            Setting + " requires mariadb, mysql, postgresql, sqlserver or sqlite."),
    };

    /// <summary>Configures the context that holds the SCIM store.</summary>
    internal static void UseStore(
        DbContextOptionsBuilder options,
        DemoEngine engine,
        string connectionString,
        string tablePrefix
    )
    {
        _ = engine switch
        {
            DemoEngine.MariaDb => options.UseScimMySql(connectionString, tablePrefix, DemoServer.Version),
            DemoEngine.MySql => options.UseScimMySql(connectionString, tablePrefix, s_mySql),
            DemoEngine.PostgreSql => options.UseScimPostgreSql(connectionString, tablePrefix, s_postgreSql),
            DemoEngine.SqlServer => options.UseScimSqlServer(connectionString, tablePrefix, EfCompatibilityLevel),
            DemoEngine.Sqlite => options.UseScimSqlite(connectionString, tablePrefix),
            _ => throw new ArgumentOutOfRangeException(nameof(engine)),
        };
    }

    /// <summary>Configures a context of the application that has its own connection.</summary>
    internal static void UseApplication(
        DbContextOptionsBuilder options,
        DemoEngine engine,
        string connectionString
    )
    {
        _ = engine switch
        {
            DemoEngine.MariaDb => options.UseMySql(connectionString, DemoServer.Version),
            DemoEngine.MySql => options.UseMySql(connectionString, s_mySql),
            DemoEngine.PostgreSql => options.UseNpgsql(
                connectionString,
                postgres => postgres.SetPostgresVersion(s_postgreSql)),
            DemoEngine.SqlServer => options.UseSqlServer(
                connectionString,
                server => server.UseCompatibilityLevel(EfCompatibilityLevel)),
            DemoEngine.Sqlite => options.UseSqlite(connectionString),
            _ => throw new ArgumentOutOfRangeException(nameof(engine)),
        };
    }

    /// <summary>Configures a context of the application on the connection of the SCIM store.</summary>
    internal static void UseApplication(
        DbContextOptionsBuilder options,
        DemoEngine engine,
        DbConnection connection
    )
    {
        _ = engine switch
        {
            DemoEngine.MariaDb => options.UseMySql(connection, DemoServer.Version),
            DemoEngine.MySql => options.UseMySql(connection, s_mySql),
            DemoEngine.PostgreSql => options.UseNpgsql(
                connection,
                postgres => postgres.SetPostgresVersion(s_postgreSql)),
            DemoEngine.SqlServer => options.UseSqlServer(
                connection,
                server => server.UseCompatibilityLevel(EfCompatibilityLevel)),
            DemoEngine.Sqlite => options.UseSqlite(connection),
            _ => throw new ArgumentOutOfRangeException(nameof(engine)),
        };
    }
}
