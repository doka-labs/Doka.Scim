namespace Doka.EntityFrameworkCore.Scim.Sqlite;

/// <summary>Registers SCIM inside the native UseSqlite options callback, next to the provider settings.</summary>
[PublicAPI]
public static class ScimSqliteOptionsBuilderExtensions
{
    /// <summary>Provides SCIM registration on the existing native provider builder.</summary>
    /// <param name="optionsBuilder">The existing native provider builder.</param>
    extension(
        SqliteDbContextOptionsBuilder optionsBuilder
    )
    {
        /// <summary>
        /// Registers the membership graph and the SCIM rules of this database engine. A context that uses the SCIM
        /// store must call this inside the provider callback; the SCIM adapter shortcuts call it themselves.
        /// </summary>
        /// <returns>The same native provider builder.</returns>
        /// <exception cref="ArgumentNullException">The native provider builder is null.</exception>
        public SqliteDbContextOptionsBuilder UseScim()
        {
            ArgumentNullException.ThrowIfNull(optionsBuilder);
            optionsBuilder.UseGraphs();
            ScimEngineRegistration.Register(
                ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder,
                new ScimEngineOptions
                {
                    Interceptor = typeof(SqliteScimDigestFunction),
                    ServerCheck = SqliteScimLibrary.Check,
                });

            return optionsBuilder;
        }
    }
}
