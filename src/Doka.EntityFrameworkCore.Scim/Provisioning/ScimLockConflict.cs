namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Recognizes a unit or statement that the engine rolled back in favor of a concurrent one.</summary>
internal static class ScimLockConflict
{
    /// <summary>Reports whether the engine ended the work with a serialization failure or as a deadlock victim.</summary>
    internal static bool IsLost(
        DbContext context,
        Exception error
    ) => Causes(error)
        .Any(cause => IsLost(context.Database.ProviderName, cause));

    /// <summary>Gets the database errors behind a failure, through wrapping and aggregated exceptions.</summary>
    /// <remarks>
    /// Npgsql can wrap the provider error in both an execution-strategy and a SaveChanges exception. A graph read
    /// that fails reports the failures of its workspace cleanup beside its own error; in a transaction the engine
    /// aborted, they follow from the first one.
    /// </remarks>
    internal static IEnumerable<DbException> Causes(
        Exception error
    )
    {
        var pending = new Stack<Exception>();
        pending.Push(error);
        while (pending.TryPop(out var current))
        {
            if (current is DbException database)
            {
                yield return database;
            }

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.Reverse())
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }

    // WHY: SqlClient reports no SQLSTATE; it records the engine error number of the first error under
    // HelpLink.EvtID. SQL Server rolls back the whole transaction of a deadlock victim (1205).
    // https://github.com/dotnet/SqlClient/blob/main/src/Microsoft.Data.SqlClient/src/Microsoft/Data/SqlClient/SqlException.cs
    // https://learn.microsoft.com/en-us/sql/relational-databases/errors-events/mssqlserver-1205-database-engine-error
    private static bool IsLost(
        string? provider,
        DbException cause
    ) => cause.SqlState is "40001" or "40P01"
        || (provider == "Doka.EntityFrameworkCore.MySql" && cause.Data["Server Error Code"] is 1020 or 1213)
        || (provider == "Microsoft.EntityFrameworkCore.SqlServer" && cause.Data["HelpLink.EvtID"] is "1205");
}
