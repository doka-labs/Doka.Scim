namespace Doka.EntityFrameworkCore.Scim.MySql;

/// <summary>Registers the SCIM adapter on a strongly typed host options builder.</summary>
[PublicAPI]
public static class ScimMySqlTypedExtensions
{
    /// <summary>Extends a strongly typed EF options builder with the MySql adapter.</summary>
    /// <param name="builder">The typed options builder of the application's context.</param>
    /// <typeparam name="TContext">The application's context type.</typeparam>
    extension<TContext>(
        DbContextOptionsBuilder<TContext> builder
    )
        where TContext : DbContext
    {
        /// <summary>Configures the provider and SCIM store and returns the original typed builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimMySql(
            string connectionString,
            string tablePrefix = "",
            MySqlServerVersion? serverVersion = null
        )
        {
            ScimMySqlExtensions.UseScimMySql(builder, connectionString, tablePrefix, serverVersion);
            return builder;
        }

        /// <summary>Registers SCIM on the caller's connection and preserves the typed options builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimMySqlConnection(
            DbConnection connection,
            string tablePrefix = "",
            MySqlServerVersion? serverVersion = null
        )
        {
            ScimMySqlExtensions.UseScimMySqlConnection(builder, connection, tablePrefix, serverVersion);
            return builder;
        }
    }
}
