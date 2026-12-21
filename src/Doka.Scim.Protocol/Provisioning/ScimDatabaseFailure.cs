using System.Data.Common;

namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Recognizes a database failure that an operation may still report as an unconfirmed result.</summary>
internal static class ScimDatabaseFailure
{
    /// <summary>
    ///     Gets whether the failure came from the database and the operation can still answer: the response has not
    ///     started and the caller has not given up.
    /// </summary>
    internal static bool CanReport(
        Exception error,
        bool responseStarted,
        CancellationToken callerCancellationToken
    )
    {
        if (responseStarted
            || callerCancellationToken.IsCancellationRequested
            || error is OperationCanceledException)
        {
            return false;
        }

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
