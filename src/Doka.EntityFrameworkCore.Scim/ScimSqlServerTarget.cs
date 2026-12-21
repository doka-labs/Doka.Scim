namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSqlServerTarget
{
    internal const string Annotation = "Doka.Scim:SqlServerEfLevel";

    internal static int? Read(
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
            return null;
        }

        var evidence = new Dictionary<string, string>(StringComparer.Ordinal);
        provider.Info.PopulateDebugInfo(evidence);

        return evidence.TryGetValue("EngineType", out var engine)
            && engine == "SqlServer"
            && evidence.TryGetValue("SqlServerCompatibilityLevel", out var value)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var level)
                ? level
                : null;
    }
}
