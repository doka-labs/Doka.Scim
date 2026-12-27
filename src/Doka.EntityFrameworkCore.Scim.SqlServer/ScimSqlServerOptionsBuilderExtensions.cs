namespace Doka.EntityFrameworkCore.Scim.SqlServer;

/// <summary>Registers SCIM inside the native UseSqlServer options callback, next to the provider settings.</summary>
[PublicAPI]
public static class ScimSqlServerOptionsBuilderExtensions
{
    /// <summary>Provides SCIM registration on the existing native provider builder.</summary>
    /// <param name="optionsBuilder">The existing native provider builder.</param>
    extension(
        SqlServerDbContextOptionsBuilder optionsBuilder
    )
    {
        /// <summary>
        /// Registers the membership graph and the SCIM rules of this database engine. A context that uses the SCIM
        /// store must call this inside the provider callback; the SCIM adapter shortcuts call it themselves.
        /// </summary>
        /// <remarks>
        /// A level passed to <c>UseScimSqlServer</c> before stays recorded; EF fails to build the model when it
        /// generates SQL for another one. Without a recorded level, the level of the native options applies.
        /// </remarks>
        /// <returns>The same native provider builder.</returns>
        /// <exception cref="ArgumentNullException">The native provider builder is null.</exception>
        public SqlServerDbContextOptionsBuilder UseScim()
        {
            ArgumentNullException.ThrowIfNull(optionsBuilder);

            // WHY: The native options may be configured again after the host passed a level to the adapter. The level
            // stays recorded, so the model check notices that EF now generates SQL for another one.
            var level = Builder(optionsBuilder)
                .Options
                .FindExtension<ScimEngineOptions>()
                ?.SqlServerLevel;

            return Register(optionsBuilder, level);
        }

        /// <summary>Registers SCIM like <c>UseScim()</c> for the level the host passed to the adapter.</summary>
        internal SqlServerDbContextOptionsBuilder UseScimLevel(
            int level
        ) => Register(optionsBuilder.UseCompatibilityLevel(level), level);
    }

    private static SqlServerDbContextOptionsBuilder Register(
        SqlServerDbContextOptionsBuilder optionsBuilder,
        int? level
    )
    {
        optionsBuilder.UseGraphs();
        ScimEngineRegistration.Register(Builder(optionsBuilder), new ScimEngineOptions { SqlServerLevel = level });

        return optionsBuilder;
    }

    private static DbContextOptionsBuilder Builder(
        SqlServerDbContextOptionsBuilder optionsBuilder
    ) => ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
}
