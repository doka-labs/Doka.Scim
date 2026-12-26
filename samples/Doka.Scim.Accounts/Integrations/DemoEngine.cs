namespace Doka.Scim.Accounts.Integrations;

/// <summary>Names the database engine a directory example runs on, with the server line it targets.</summary>
public enum DemoEngine
{
    /// <summary>MariaDB 12.3, or the line that <c>SCIM_DEMO_MARIADB_VERSION</c> names.</summary>
    MariaDb,

    /// <summary>MySQL 9.7.</summary>
    MySql,

    /// <summary>PostgreSQL 18.</summary>
    PostgreSql,

    /// <summary>SQL Server 2025 with the EF compatibility level 150.</summary>
    SqlServer,

    /// <summary>SQLite with the native library of the EF Core package.</summary>
    Sqlite,
}
