using System.Data.Common;

namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Recognizes failures of the database and what they mean for the operation.</summary>
internal static class ScimDatabaseFailure
{
    private const string UnconfirmedCommit = "Doka.Scim.UnconfirmedCommit";

    /// <summary>
    ///     Gets whether the failure came from the database and the operation can still answer: the response has not
    ///     started and the caller has not given up.
    /// </summary>
    internal static bool CanReport(
        Exception error,
        bool responseStarted,
        CancellationToken callerCancellationToken
    ) => !responseStarted
        && !callerCancellationToken.IsCancellationRequested
        && error is not OperationCanceledException
        && IsCause(error);

    /// <summary>
    ///     Marks a failure of the commit itself: the change may be stored, so no layer may report it as undone.
    /// </summary>
    internal static void MarkUnconfirmedCommit(
        Exception error
    ) => error.Data[UnconfirmedCommit] = true;

    /// <summary>Gets whether the failure left open whether its change was committed.</summary>
    internal static bool IsUnconfirmedCommit(
        Exception error
    )
    {
        for (var cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause.Data.Contains(UnconfirmedCommit))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Gets whether a command the token canceled ended with a database failure instead of a cancellation.
    /// </summary>
    /// <remarks>
    ///     WHY: SqlClient reports a command canceled through its token as a SqlException.
    ///     https://github.com/dotnet/SqlClient/issues/26
    /// </remarks>
    internal static bool IsCanceled(
        Exception error,
        CancellationToken cancellationToken
    ) => cancellationToken.IsCancellationRequested
        && error is not OperationCanceledException
        && IsCause(error)
        && !IsUnconfirmedCommit(error);

    /// <summary>Gets whether the failure came from the database, directly or behind wrapping exceptions.</summary>
    internal static bool IsCause(
        Exception error
    )
    {
        for (var cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbException)
            {
                return true;
            }
        }

        return false;
    }
}
