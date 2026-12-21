namespace Doka.EntityFrameworkCore.Scim.SqlServer;

/// <summary>Registers the SCIM adapter on a strongly typed host options builder.</summary>
[PublicAPI]
public static class ScimSqlServerTypedExtensions
{
    /// <summary>Extends a strongly typed EF options builder with the SqlServer adapter.</summary>
    /// <param name="builder">The typed options builder of the application's context.</param>
    /// <typeparam name="TContext">The application's context type.</typeparam>
    extension<TContext>(
        DbContextOptionsBuilder<TContext> builder
    )
        where TContext : DbContext
    {
        /// <summary>Configures the provider and SCIM store and returns the original typed builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimSqlServer(
            string connectionString
        )
        {
            ScimSqlServerExtensions.UseScimSqlServer(builder, connectionString);
            return builder;
        }

        /// <summary>Configures the provider and SCIM store and returns the original typed builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimSqlServer(
            string connectionString,
            string tablePrefix
        )
        {
            ScimSqlServerExtensions.UseScimSqlServer(builder, connectionString, tablePrefix);
            return builder;
        }

        // WHY: The overload set is published API. Shorter calls bind to the overloads that keep the configured level;
        // the defaults here only serve named-argument calls.
        // ReSharper disable MethodOverloadWithOptionalParameter
        /// <summary>Configures the provider and SCIM store and returns the original typed builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimSqlServer(
                string connectionString,
                string tablePrefix = "",
                int compatibilityLevel = 150
            )

            // ReSharper restore MethodOverloadWithOptionalParameter
        {
            ScimSqlServerExtensions.UseScimSqlServer(builder, connectionString, tablePrefix, compatibilityLevel);
            return builder;
        }

        /// <summary>Configures the provider and SCIM store and returns the original typed builder.</summary>
        public DbContextOptionsBuilder<TContext> UseScimSqlServerConnection(
            DbConnection connection,
            string tablePrefix = "",
            int? compatibilityLevel = null
        )
        {
            ScimSqlServerExtensions.UseScimSqlServerConnection(builder, connection, tablePrefix, compatibilityLevel);
            return builder;
        }
    }
}
