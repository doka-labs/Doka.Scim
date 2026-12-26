namespace Doka.EntityFrameworkCore.Scim.MySql;

/// <summary>Names the server the SQL is generated for when a host selects only the product.</summary>
[PublicAPI]
public static class ScimMySqlServers
{
    /// <summary>
    ///     The text MariaDB 10.x puts in front of its version for old replication clients; 11.0 and later omit it.
    ///     https://mariadb.com/docs/server/reference/clientserver-protocol/1-connecting/connection
    /// </summary>
    private const string ReplicationPrefix = "5.5.5-";

    private static readonly Version s_oldestMariaDb = new(10, 11);
    private static readonly Version s_oldestMySql = new(8, 4);

    /// <summary>Gets MariaDB 12.3, the server the adapter uses without a selection.</summary>
    public static MySqlServerVersion MariaDb { get; } = MySqlServerVersion.MariaDb(new Version(12, 3));

    /// <summary>Gets MySQL 9.7.</summary>
    public static MySqlServerVersion MySql { get; } = MySqlServerVersion.MySql(new Version(9, 7));

    internal static string? Check(
        IDbContextOptions options,
        DbConnection connection
    ) => Configured(options) is { } configured
        ? Describe(configured, WithoutReplicationPrefix(connection.ServerVersion))
        : null;

    /// <summary>Reads the server the SQL of the context is generated for.</summary>
    internal static MySqlServerVersion? Configured(
        IDbContextOptions options
    )
    {
        const string mariaDb = "MariaDB ";
        const string mySql = "MySQL ";
        var text = ScimServerVersion.ReadProvider(options, "using Doka MySql (", ')');
        if (text is null)
        {
            return null;
        }

        if (text.StartsWith(mariaDb, StringComparison.Ordinal)
            && ScimServerVersion.Read(text[mariaDb.Length..]) is { } maria)
        {
            return MySqlServerVersion.MariaDb(maria);
        }

        return text.StartsWith(mySql, StringComparison.Ordinal)
            && ScimServerVersion.Read(text[mySql.Length..]) is { } oracle
                ? MySqlServerVersion.MySql(oracle)
                : null;
    }

    /// <summary>Describes why the configured server does not match the reported one, or returns null.</summary>
    internal static string? Describe(
        MySqlServerVersion configured,
        string reported
    )
    {
        var mariaDb = reported.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
        if (mariaDb != configured.IsMariaDb)
        {
            return $"The context generates SQL for {Product(configured.IsMariaDb)}, but the server reports "
                + $"{Product(mariaDb)} {reported}. Pass ScimMySqlServers.{(mariaDb ? "MariaDb" : "MySql")} or the "
                + "version of the server to the SCIM adapter.";
        }

        return ScimServerVersion.DescribeTooOld(
            Product(mariaDb),
            reported,
            mariaDb
                ? s_oldestMariaDb
                : s_oldestMySql,
            configured.Version);
    }

    /// <summary>Returns the version of the server without the prefix of MariaDB 10.x.</summary>
    internal static string WithoutReplicationPrefix(
        string reported
    ) => reported.StartsWith(ReplicationPrefix, StringComparison.Ordinal)
        && reported.Contains("MariaDB", StringComparison.OrdinalIgnoreCase)
            ? reported[ReplicationPrefix.Length..]
            : reported;

    private static string Product(
        bool mariaDb
    ) => mariaDb
        ? "MariaDB"
        : "MySQL";
}
