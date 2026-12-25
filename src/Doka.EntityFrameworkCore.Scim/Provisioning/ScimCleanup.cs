namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Runs a statement that clears or removes rows whose time has passed and that commits on its own.</summary>
internal static class ScimCleanup
{
    /// <summary>
    ///     Runs the statement and returns the number of rows it changed. A statement that lost a lock conflict runs
    ///     again, at most four times.
    /// </summary>
    /// <remarks>
    ///     WHY: Several hosts clean the same tables at the same time, and an engine with row locks can end one of two
    ///     such statements. The engine rolled it back completely, and it selects its rows by their state, so running
    ///     it again applies nothing twice. Without the repetition one lost conflict would end the whole pass of a
    ///     worker. In a transaction of the host, and under a host strategy that retries, the host repeats the work.
    /// </remarks>
    /// <param name="context">The context that runs the statement.</param>
    /// <param name="statement">Runs one statement that selects its rows by their state.</param>
    /// <param name="cancellationToken">Ends the statement and the waits between its repetitions.</param>
    internal static async Task<int> RunAsync(
        DbContext context,
        Func<CancellationToken, Task<int>> statement,
        CancellationToken cancellationToken
    )
    {
        for (var attempt = 0;; attempt++)
        {
            try
            {
                return await statement(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (attempt < 4
                && context.Database.CurrentTransaction is null
                && Transaction.Current is null
                && !ScimStoreExecution.HostRetries(context)
                && ScimLockConflict.IsLost(context, error))
            {
                ScimTelemetry.Conflict(error, "serialization");
                ScimTelemetry.Repeat("cleanup");
                await ScimConflictBackoff
                    .DelayAsync(attempt, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }
}
