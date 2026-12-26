namespace Doka.EntityFrameworkCore.Scim.PostgreSql;

/// <summary>Compares the connected PostgreSQL server with the version the SQL is generated for.</summary>
internal static class PostgreSqlScimServer
{
    /// <summary>The version the adapter uses when the host passes none.</summary>
    internal static readonly Version Default = new(18, 0);

    private static readonly Version s_oldest = new(15, 0);

    internal static string? Check(
        IDbContextOptions options,
        DbConnection connection
    ) => Describe(Configured(options) ?? s_oldest, connection.ServerVersion);

    /// <summary>Reads the version the SQL of the context is generated for, or null when the host set none.</summary>
    internal static Version? Configured(
        IDbContextOptions options
    ) => ScimServerVersion.ReadProvider(options, "PostgresVersion=", ' ') is { } text
        ? ScimServerVersion.Read(text)
        : null;

    /// <summary>Describes why the configured server does not match the reported one, or returns null.</summary>
    internal static string? Describe(
        Version configured,
        string reported
    ) => ScimServerVersion.DescribeTooOld("PostgreSQL", reported, s_oldest, new Version(configured.Major, 0));
}
