namespace Doka.EntityFrameworkCore.Scim;

/// <summary>What the EF options say about SQL Server: another provider, a known level or an unknown level.</summary>
/// <param name="IsSqlServer">Whether the options configure the SQL Server provider of EF.</param>
/// <param name="Level">The compatibility level EF generates SQL for, or null when EF does not report one.</param>
internal readonly record struct ScimSqlServerTarget(
    bool IsSqlServer,
    int? Level
)
{
    internal const string Annotation = "Doka.Scim:SqlServerEfLevel";

    /// <summary>Reads the target without judging it, so that a readiness check can report an unknown level.</summary>
    internal static ScimSqlServerTarget Read(
        IDbContextOptions options
    )
    {
        var provider = options.Extensions.SingleOrDefault(extension => extension.Info.IsDatabaseProvider);
        if (provider
                ?.GetType()
                .Assembly
                .GetName()
                .Name
            != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return default;
        }

        // WHY: EF publishes the level only on an internal options type. Its debug information is public but documents
        // no key, so a missing or changed entry means an unknown level and never another provider.
        var evidence = new Dictionary<string, string>(StringComparer.Ordinal);
        provider.Info.PopulateDebugInfo(evidence);

        return new ScimSqlServerTarget(
            true,
            evidence.TryGetValue("EngineType", out var engine)
            && engine == "SqlServer"
            && evidence.TryGetValue("SqlServerCompatibilityLevel", out var value)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var level)
                ? level
                : null);
    }

    /// <summary>Returns the level a SCIM model must be bound to, or null for another provider.</summary>
    /// <exception cref="ScimSqlServerTargetException">
    ///     The level is unknown, or it differs from the one the host passed to the SCIM adapter.
    /// </exception>
    internal static int? RequireLevel(
        IDbContextOptions options
    )
    {
        var target = Read(options);
        if (!target.IsSqlServer)
        {
            return null;
        }

        if (target.Level is not { } level)
        {
            throw new ScimSqlServerTargetException(
                "EF does not report which SQL Server compatibility level it generates SQL for, so the SCIM model "
                + "cannot be bound to it. Use an EF Core version and a database engine the SCIM adapter supports.",
                null);
        }

        if (options.FindExtension<ScimEngineOptions>()
                ?.SqlServerLevel is { } configured
            && configured != level)
        {
            throw new ScimSqlServerTargetException(
                $"The SCIM adapter was configured for SQL Server compatibility level {configured}, but EF generates "
                + $"SQL for level {level}. Pass the level EF shall use to the SCIM adapter.",
                level);
        }

        return level;
    }
}
