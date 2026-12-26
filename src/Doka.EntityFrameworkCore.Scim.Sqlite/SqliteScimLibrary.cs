namespace Doka.EntityFrameworkCore.Scim.Sqlite;

/// <summary>Checks the native SQLite library the process has loaded.</summary>
internal static class SqliteScimLibrary
{
    private static readonly Version s_oldest = new(3, 46, 1);

    internal static string? Check(
        IDbContextOptions options,
        DbConnection connection
    ) => Describe(connection.ServerVersion, SourceId(connection), HasJson(connection));

    /// <summary>Describes why the store cannot use the library, or returns null.</summary>
    internal static string? Describe(
        string reported,
        string source,
        bool hasJson
    )
    {
        if (ScimServerVersion.Read(reported) is not { } version
            || version < s_oldest)
        {
            return $"The SCIM store requires SQLite {s_oldest} or later, but the loaded library is {reported} "
                + $"({source}).";
        }

        // WHY: The version does not tell whether the build left out the JSON functions, which EF uses for the lists of
        // values in a query.
        return hasJson
            ? null
            : $"The loaded SQLite library {reported} ({source}) has no JSON functions, which the SCIM store requires.";
    }

    private static bool HasJson(
        DbConnection connection
    )
    {
        try
        {
            return Read(connection, "SELECT json_array_length('[1]')") is 1L;
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 1)
        {
            // WHY: SQLite answers a call of an unknown function with its generic error 1.
            return false;
        }
    }

    private static string SourceId(
        DbConnection connection
    ) => Read(connection, "SELECT sqlite_source_id()") as string ?? "unknown build";

    private static object? Read(
        DbConnection connection,
        string text
    )
    {
        using var command = connection.CreateCommand();
        command.CommandText = text;

        return command.ExecuteScalar();
    }
}
