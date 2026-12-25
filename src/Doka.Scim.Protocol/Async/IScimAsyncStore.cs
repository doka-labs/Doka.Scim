namespace Doka.Scim.Protocol.Async;

/// <summary>Durable acceptance, guarded execution and historical result access for one SCIM store.</summary>
[PublicAPI]
public interface IScimAsyncStore
{
    /// <summary>
    ///     Commits the authenticated request and, for POST, its permanent resource identity before returning.
    /// </summary>
    Task AcceptAsync(
        ScimAsyncIntent intent,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Commits the entire Bulk directory, original child correlations and POST reservations in one transaction.
    /// </summary>
    Task AcceptBatchAsync(
        IReadOnlyList<ScimAsyncIntent> intents,
        CancellationToken cancellationToken
    );

    /// <summary>Reads scoped directory navigation without loading commands or results.</summary>
    Task<IReadOnlyList<ScimAsyncBatchEntry>> DirectoryAsync(
        string directory,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Captures the inclusive upper key of the current pending recovery pass without reading request data.
    /// </summary>
    Task<ScimAsyncPosition?> FindPendingEndAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Finds prior pending work for a worker after process restart.</summary>
    Task<IReadOnlyList<ScimAsyncRecord>> FindPendingAsync(
        int maximum,
        ScimAsyncPosition? after,
        CancellationToken cancellationToken
    ) => ReadPendingWindowAsync(maximum, after, null, cancellationToken);

    /// <summary>
    ///     Finds prior pending work in key order, optionally through the inclusive end of a recovery pass.
    /// </summary>
    Task<IReadOnlyList<ScimAsyncRecord>> ReadPendingWindowAsync(
        int maximum,
        ScimAsyncPosition? after,
        ScimAsyncPosition? through,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Removes expired protected sensitive bodies in bounded batches.
    /// </summary>
    Task<int> PurgeSensitiveAsync(
        int maximum,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Records that a worker picks a still-pending operation now. Returns the recorded instant, or null when the
    ///     operation is no longer pending.
    /// </summary>
    /// <remarks>
    ///     The claim is a diagnostic mark. It does not reserve the operation: a pending operation stays recoverable
    ///     by every worker, and only the commit of its terminal state decides which attempt took effect.
    /// </remarks>
    Task<DateTimeOffset?> ClaimAsync(
        ScimAsyncIntent intent,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Withdraws the claim recorded at the given instant from an operation whose attempt ended without a terminal
    ///     state. A newer claim of another attempt stays.
    /// </summary>
    Task ReleaseClaimAsync(
        ScimAsyncIntent intent,
        DateTimeOffset claimed,
        CancellationToken cancellationToken
    );

    /// <summary>Counts pending operations as waiting, or as claimed since, or before, the given instant.</summary>
    Task<ScimAsyncBacklog> GetBacklogAsync(
        DateTimeOffset activeSince,
        CancellationToken cancellationToken
    );

    /// <summary>Counts the stored operation data that is due for removal under the given lifetimes.</summary>
    Task<ScimAsyncRetentionStatus> GetRetentionAsync(
        ScimAsyncOptions options,
        CancellationToken cancellationToken
    );

    /// <summary>Looks up an operation under the original tenant, source and requester.</summary>
    Task<ScimAsyncRecord?> FindAsync(
        string transactionId,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Reads scoped operation metadata and its protected result. The returned intent omits request and sensitive
    ///     input bytes.
    /// </summary>
    async Task<ScimAsyncRecord?> FindResultAsync(
        string transactionId,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var record = await FindAsync(transactionId, scope, cancellationToken)
            .ConfigureAwait(false);

        return record is null
            ? null
            : record with
            {
                Intent = record.Intent with
                {
                    ProtectedRequest = [],
                    ProtectedSensitiveBody = null,
                },
            };
    }

    /// <summary>
    ///     Runs a central mutation with durable completion attached to its commit, including successful no-ops.
    /// </summary>
    Task ExecuteAsync(
        ScimAsyncIntent intent,
        Func<ScimResourceSnapshot?, CancellationToken, Task<ScimAsyncTerminal>> protectCompletion,
        Func<CancellationToken, Task> mutate,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Records a definitive, rolled-back failure for a still-pending operation. Returns false and records nothing
    ///     when one of the passed operations was completed meanwhile, so that the caller decides again.
    /// </summary>
    /// <param name="intent">The operation that failed.</param>
    /// <param name="protectedCompletion">Its protected result.</param>
    /// <param name="passed">
    ///     Transaction identifiers of the earlier Bulk parts the failure counted as failed although they are pending.
    ///     The store checks them in the transaction that records the failure.
    /// </param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task<bool> FailAsync(
        ScimAsyncIntent intent,
        ScimAsyncTerminal protectedCompletion,
        IReadOnlyList<string> passed,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Reads payload-free diagnostic evidence for a completed original operation within its granted context.
    /// </summary>
    Task<ScimAsyncEvidence?> EvidenceAsync(
        string transactionId,
        ScimProvisioningScope scope,
        DateTimeOffset completedAfter,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Clears expired historical evidence while retaining still-required result and original-index bindings.
    /// </summary>
    Task<int> PurgeEvidenceAsync(
        DateTimeOffset completedBefore,
        int maximum,
        CancellationToken cancellationToken
    );

    /// <summary>Removes expired material in bounded batches, retaining a proof of permanent unavailability.</summary>
    Task<int> PurgeAsync(
        DateTimeOffset completedBefore,
        int maximum,
        CancellationToken cancellationToken
    );
}
