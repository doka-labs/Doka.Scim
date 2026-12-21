namespace Doka.Scim.Accounts;

/// <summary>
/// Names the database server the sample generates SQL for. Every context of the sample reads it here, so one
/// setting keeps the store, the recipient databases and the EF design-time factory on the same server line.
/// </summary>
internal static class DemoServer
{
    /// <summary>
    /// The environment variable with the MariaDB server version as major.minor or major.minor.patch, for example
    /// 10.11 or 11.8.10. The sample targets MariaDB 12.3 when it is not set.
    /// </summary>
    internal const string Setting = "SCIM_DEMO_MARIADB_VERSION";

    private static readonly Version s_default = new(12, 3);

    /// <summary>Gets the configured server version.</summary>
    internal static MySqlServerVersion Version => Read(Environment.GetEnvironmentVariable(Setting));

    internal static MySqlServerVersion Read(
        string? setting
    )
    {
        if (string.IsNullOrEmpty(setting))
        {
            return MySqlServerVersion.MariaDb(s_default);
        }

        if (!System.Version.TryParse(setting, out var version)
            || version.Revision >= 0)
        {
            throw new InvalidOperationException(Setting + " requires a major.minor or major.minor.patch version.");
        }

        return MySqlServerVersion.MariaDb(version);
    }
}
