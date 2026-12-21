namespace Doka.EntityFrameworkCore.Scim.PostgreSql;

/// <summary>Configures the PostgreSql adapter on the application's own EF context.</summary>
[PublicAPI]
public static class ScimPostgreSqlExtensions
{
    private static readonly Version s_defaultServer = new(18, 0);

    /// <summary>Extends the application's EF options builder with the PostgreSql adapter.</summary>
    /// <param name="builder">The options builder of the application's context.</param>
    extension(
        DbContextOptionsBuilder builder
    )
    {
        /// <summary>Configures the database provider and the shared SCIM model with an optional table prefix.</summary>
        public DbContextOptionsBuilder UseScimPostgreSql(
            string connectionString,
            string tablePrefix = "",
            Version? serverVersion = null
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

            return builder
                .UseNpgsql(
                    connectionString,
                    options => options
                        .SetPostgresVersion(serverVersion ?? s_defaultServer)
                        .UseScim())
                .UseScimStore(tablePrefix);
        }

        /// <summary>Registers SCIM and its membership graph on a connection owned by the host.</summary>
        public DbContextOptionsBuilder UseScimPostgreSqlConnection(
            DbConnection connection,
            string tablePrefix = "",
            Version? serverVersion = null
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(connection);

            return builder
                .UseNpgsql(
                    connection,
                    options => options
                        .SetPostgresVersion(serverVersion ?? s_defaultServer)
                        .UseScim())
                .UseScimStore(tablePrefix);
        }
    }
}
