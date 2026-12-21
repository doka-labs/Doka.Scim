namespace Doka.EntityFrameworkCore.Scim.PostgreSql;

/// <summary>Registers the SCIM adapter on a strongly typed host options builder.</summary>
[PublicAPI]
public static class ScimPostgreSqlTypedExtensions
{
    /// <summary>Extends a strongly typed EF options builder with the PostgreSql adapter.</summary>
    /// <param name="builder">The typed options builder of the application's context.</param>
    /// <typeparam name="TContext">The application's context type.</typeparam>
    extension<TContext>(
        DbContextOptionsBuilder<TContext> builder
    )
        where TContext : DbContext
    {
        /// <summary>Configures the provider and SCIM store and returns the original typed builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimPostgreSql(
            string connectionString,
            string tablePrefix = "",
            Version? serverVersion = null
        )
        {
            ScimPostgreSqlExtensions.UseScimPostgreSql(builder, connectionString, tablePrefix, serverVersion);
            return builder;
        }

        /// <summary>Registers SCIM on the caller's connection and preserves the typed options builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimPostgreSqlConnection(
            DbConnection connection,
            string tablePrefix = "",
            Version? serverVersion = null
        )
        {
            ScimPostgreSqlExtensions.UseScimPostgreSqlConnection(builder, connection, tablePrefix, serverVersion);
            return builder;
        }
    }
}
