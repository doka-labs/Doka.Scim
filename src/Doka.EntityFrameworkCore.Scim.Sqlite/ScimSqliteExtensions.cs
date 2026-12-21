namespace Doka.EntityFrameworkCore.Scim.Sqlite;

/// <summary>Configures the Sqlite adapter on the application's own EF context.</summary>
[PublicAPI]
public static class ScimSqliteExtensions
{
    /// <summary>Extends the application's EF options builder with the Sqlite adapter.</summary>
    /// <param name="builder">The options builder of the application's context.</param>
    extension(
        DbContextOptionsBuilder builder
    )
    {
        /// <summary>Configures the database provider and the shared SCIM model with an optional table prefix.</summary>
        public DbContextOptionsBuilder UseScimSqlite(
            string connectionString,
            string tablePrefix = ""
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

            return builder
                .UseSqlite(connectionString, options => options.UseScim())
                .UseScimStore(tablePrefix);
        }

        /// <summary>Registers SCIM and its membership graph on a connection owned by the host.</summary>
        public DbContextOptionsBuilder UseScimSqliteConnection(
            DbConnection connection,
            string tablePrefix = ""
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(connection);

            return builder
                .UseSqlite(connection, options => options.UseScim())
                .UseScimStore(tablePrefix);
        }
    }
}
