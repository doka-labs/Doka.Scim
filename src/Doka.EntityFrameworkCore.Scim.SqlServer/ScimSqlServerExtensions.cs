namespace Doka.EntityFrameworkCore.Scim.SqlServer;

/// <summary>Configures the SqlServer adapter on the application's own EF context.</summary>
[PublicAPI]
public static class ScimSqlServerExtensions
{
    /// <summary>Extends the application's EF options builder with the SqlServer adapter.</summary>
    /// <param name="builder">The options builder of the application's context.</param>
    extension(
        DbContextOptionsBuilder builder
    )
    {
        /// <summary>Uses the existing SQL generation level or EF150 for a new SCIM configuration.</summary>
        /// <remarks>
        ///     The adapter records the level. EF fails to build or load the model when it generates SQL for another
        ///     level, for example after a later <c>UseSqlServer</c> call, or does not report its level.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        ///     The builder already uses SQL Server, and EF reports no level or one outside the SCIM matrix.
        /// </exception>
        public DbContextOptionsBuilder UseScimSqlServer(
            string connectionString
        ) => builder.UseScimSqlServer(connectionString, string.Empty);

        /// <summary>Preserves the host SQL generation level and registers the fixed SCIM table prefix.</summary>
        /// <remarks>
        ///     The adapter records the level. EF fails to build or load the model when it generates SQL for another
        ///     level, for example after a later <c>UseSqlServer</c> call, or does not report its level.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        ///     The builder already uses SQL Server, and EF reports no level or one outside the SCIM matrix.
        /// </exception>
        public DbContextOptionsBuilder UseScimSqlServer(
            string connectionString,
            string tablePrefix
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

            return builder.UseScimSqlServer(connectionString, tablePrefix, ConfiguredLevel(builder));
        }

        // WHY: The overload set is published API. Shorter calls bind to the overloads that keep the configured level;
        // the defaults here only serve named-argument calls.
        // ReSharper disable MethodOverloadWithOptionalParameter
        /// <summary>Configures the database provider and the shared SCIM model with an optional table prefix.</summary>
        /// <remarks>
        ///     The adapter records the level. EF fails to build or load the model when it generates SQL for another
        ///     level, for example after a later <c>UseSqlServer</c> call, or does not report its level.
        /// </remarks>
        public DbContextOptionsBuilder UseScimSqlServer(
                string connectionString,
                string tablePrefix = "",
                int compatibilityLevel = 150
            )

            // ReSharper restore MethodOverloadWithOptionalParameter
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
            if (!ScimSqlServerCompatibility.IsLevel(compatibilityLevel))
            {
                throw new ArgumentOutOfRangeException(nameof(compatibilityLevel));
            }

            return builder
                .UseSqlServer(connectionString, options => options.UseScimLevel(compatibilityLevel))
                .UseScimStore(tablePrefix);
        }

        /// <summary>
        ///     Registers SCIM and Graph on the host's connection using the explicit or configured compatibility level.
        /// </summary>
        /// <remarks>
        ///     The adapter records the level. EF fails to build or load the model when it generates SQL for another
        ///     level, for example after a later <c>UseSqlServer</c> call, or does not report its level.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        ///     No level is passed, the builder already uses SQL Server, and EF reports no
        ///     level or one outside the SCIM matrix.
        /// </exception>
        public DbContextOptionsBuilder UseScimSqlServerConnection(
            DbConnection connection,
            string tablePrefix = "",
            int? compatibilityLevel = null
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(connection);
            var level = compatibilityLevel ?? ConfiguredLevel(builder);
            if (!ScimSqlServerCompatibility.IsLevel(level))
            {
                throw new ArgumentOutOfRangeException(nameof(compatibilityLevel));
            }

            return builder
                .UseSqlServer(connection, options => options.UseScimLevel(level))
                .UseScimStore(tablePrefix);
        }
    }

    // WHY: CA2208 does not recognize the receiver of an extension block as a parameter, so the classic form keeps
    // the ArgumentException that names the context verifiable.
    /// <summary>
    ///     Reads the current database's engine edition, version and level alongside the effective EF SQL generator
    ///     target.
    /// </summary>
    /// <returns>
    ///     The evidence that exists. <see cref="ScimSqlServerCompatibility.Failure" /> holds the error when the server
    ///     does not answer, or when the SCIM model refuses the level EF generates SQL for. A refused level ends the
    ///     reading before the server is asked.
    /// </returns>
    /// <exception cref="ArgumentException">The context does not use SQL Server.</exception>
    public static async Task<ScimSqlServerCompatibility> ReadScimSqlServerCompatibilityAsync(
        this DbContext context,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        int? efLevel;
        try
        {
            if (!context.Database.IsSqlServer())
            {
                throw new ArgumentException("The context must use SQL Server.", nameof(context));
            }

            efLevel = ScimSqlServerTarget.Read(context.GetService<IDbContextOptions>())
                .Level;
        }
        catch (ScimSqlServerTargetException error)
        {
            // WHY: EF builds the model before it hands out the first service of a context. A level the model refuses
            // therefore ends the reading before the server can answer, and a readiness check needs it as a report.
            return new ScimSqlServerCompatibility(null, null, null, error.Level) { Failure = error };
        }

        try
        {
            await context
                .Database
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await using var command = context
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
                if (context.Database.GetCommandTimeout() is { } timeout)
                {
                    command.CommandTimeout = timeout;
                }

                command.CommandText = """
                SELECT CONVERT(varchar(64), SERVERPROPERTY('ProductVersion')),
                       CONVERT(int, SERVERPROPERTY('EngineEdition')),
                       (SELECT CONVERT(int, compatibility_level) FROM sys.databases WHERE database_id = DB_ID())
                """;

                await using var result = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (await result
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    var version = !result.IsDBNull(0) && Version.TryParse(result.GetString(0), out var parsed)
                        ? parsed
                        : null;

                    return new ScimSqlServerCompatibility(
                        version,
                        result.IsDBNull(1)
                            ? null
                            : result.GetInt32(1),
                        result.IsDBNull(2)
                            ? null
                            : result.GetInt32(2),
                        efLevel);
                }
            }
            finally
            {
                await context
                    .Database
                    .CloseConnectionAsync()
                    .ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is DbException or TimeoutException)
        {
            // WHY: A readiness check needs the evidence that exists also when the server does not answer, so the
            // error becomes part of the report.
            cancellationToken.ThrowIfCancellationRequested();

            return new ScimSqlServerCompatibility(null, null, null, efLevel) { Failure = error };
        }

        return new ScimSqlServerCompatibility(null, null, null, efLevel);
    }

    private static int ConfiguredLevel(
        DbContextOptionsBuilder builder
    )
    {
        if (builder.Options.Extensions.All(extension => !extension.Info.IsDatabaseProvider))
        {
            return 150;
        }

        var level = ScimSqlServerTarget.Read(builder.Options)
            .Level;

        if (level is not { } compatibilityLevel
            || !ScimSqlServerCompatibility.IsLevel(compatibilityLevel))
        {
            throw new InvalidOperationException(
                "The existing SQL Server EF compatibility level is unavailable or outside the SCIM matrix.");
        }

        return compatibilityLevel;
    }
}
