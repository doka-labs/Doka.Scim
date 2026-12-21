namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSqlCollation
{
    internal static string Ordinal(
        string? provider
    ) => provider switch
    {
        "Doka.EntityFrameworkCore.MySql" => "utf8mb4_bin",
        "Microsoft.EntityFrameworkCore.Sqlite" => "BINARY",
        "Microsoft.EntityFrameworkCore.SqlServer" => "Latin1_General_100_BIN2",
        "Npgsql.EntityFrameworkCore.PostgreSQL" => "C",
        _ => throw new InvalidOperationException(
            "The identity query provider has no registered binary comparison strategy."),
    };
}
