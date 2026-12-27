namespace Doka.EntityFrameworkCore.Scim.SqlServer;

/// <summary>Describes independently observed SQL Server and EF generator compatibility evidence.</summary>
/// <param name="ServerVersion">Product version reported by the connected server.</param>
/// <param name="EngineEdition">Engine edition reported by SERVERPROPERTY.</param>
/// <param name="DatabaseLevel">Compatibility level of the current database.</param>
/// <param name="EfLevel">
///     SQL generation compatibility level reported by the configured EF provider, or null when unknown.
/// </param>
[PublicAPI]
public sealed record ScimSqlServerCompatibility(
    Version? ServerVersion,
    int? EngineEdition,
    int? DatabaseLevel,
    int? EfLevel
)
{
    /// <summary>
    ///     Gets the error that ended the reading, or null when the server answered. The SCIM model refuses an EF level
    ///     that is unknown or differs from the one passed to the adapter; that refusal is reported here as well.
    /// </summary>
    public Exception? Failure { get; init; }

    /// <summary>
    ///     Indicates membership in the SCIM configuration matrix, or null when the available evidence cannot establish
    ///     it.
    /// </summary>
    public bool? IsWithinMatrix
    {
        get
        {
            if ((EngineEdition.HasValue && EngineEdition is not (2 or 3 or 4))
                || (ServerVersion is not null && ServerVersion.Major is not (15 or 16 or 17))
                || (DatabaseLevel.HasValue && !IsLevel(DatabaseLevel))
                || (EfLevel.HasValue && !IsLevel(EfLevel))
                || EfLevel > DatabaseLevel
                || DatabaseLevel > ServerVersion?.Major * 10
                || EfLevel > ServerVersion?.Major * 10)
            {
                return false;
            }

            return ServerVersion is null || EngineEdition is null || DatabaseLevel is null || EfLevel is null
                ? null
                : true;
        }
    }

    internal static bool IsLevel(
        int? level
    ) => level is 150 or 160 or 170;
}
