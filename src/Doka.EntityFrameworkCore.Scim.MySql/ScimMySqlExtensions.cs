namespace Doka.EntityFrameworkCore.Scim.MySql;

/// <summary>Configures the MySql adapter on the application's own EF context.</summary>
[PublicAPI]
public static class ScimMySqlExtensions
{
    private static readonly MySqlServerVersion s_defaultServer = MySqlServerVersion.MariaDb(new Version(12, 3));

    /// <summary>Extends the application's EF options builder with the MySql adapter.</summary>
    /// <param name="builder">The options builder of the application's context.</param>
    extension(
        DbContextOptionsBuilder builder
    )
    {
        /// <summary>Configures the database provider and the shared SCIM model with an optional table prefix.</summary>
        public DbContextOptionsBuilder UseScimMySql(
            string connectionString,
            string tablePrefix = "",
            MySqlServerVersion? serverVersion = null
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

            return builder
                .UseMySql(connectionString, serverVersion ?? s_defaultServer, ConfigureScim)
                .UseScimStore(tablePrefix);
        }

        /// <summary>Registers SCIM and its membership graph on a connection owned by the host.</summary>
        public DbContextOptionsBuilder UseScimMySqlConnection(
            DbConnection connection,
            string tablePrefix = "",
            MySqlServerVersion? serverVersion = null
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(connection);

            return builder
                .UseMySql(connection, serverVersion ?? s_defaultServer, ConfigureScim)
                .UseScimStore(tablePrefix);
        }
    }

    private static void ConfigureScim(
        MySqlDbContextOptionsBuilder native
    ) => native.UseScim();
}
