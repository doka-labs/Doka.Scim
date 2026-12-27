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
    ///     Captures the inclusive upper key of the current recovery pass without reading request data. Returns null
    ///     when no pending operation passes the filter.
    /// </summary>
    /// <remarks>
    ///     Parts of a Bulk request that only wait for an earlier part count towards the upper key, because the pass can
    ///     complete the earlier part and then reach them.
    /// </remarks>
    Task<ScimAsyncPosition?> FindPendingEndAsync(
        ScimAsyncDueFilter filter,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Finds the pending operations that pass the filter in key order, optionally through the inclusive end of a
    ///     recovery pass. The filter applies before the maximum.
    /// </summary>
    Task<IReadOnlyList<ScimAsyncRecord>> ReadPendingWindowAsync(
        int maximum,
        ScimAsyncDueFilter filter,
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
    ///     Takes pending operations for one attempt, all of them or none, and sets the time of their next attempt in
    ///     case this one never reports back. Returns false and changes nothing when an operation is completed or no
    ///     longer in the given state.
    /// </summary>
    /// <remarks>
    ///     The first operation must be due. The others are parts of the same dependency component: each must be due or
    ///     waiting without a claim. A claim raises <see cref="ScimAsyncRecord.Attempts" /> by one. It decides who
    ///     attempts the operation and when the next attempt starts; the outcome is decided by the commit of the
    ///     terminal state alone, so a slow attempt can still complete an operation that another one claimed again.
    /// </remarks>
    /// <param name="attempts">The states the worker read, the picked operation first.</param>
    /// <param name="provisional">When the operations are due again if the attempt never ends.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task<bool> ClaimAsync(
        IReadOnlyList<ScimAsyncAttempt> attempts,
        DateTimeOffset provisional,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Withdraws the claim of an attempt that ended without a terminal state and sets the time of the next attempt.
    ///     An operation that is no longer in the given state stays unchanged.
    /// </summary>
    Task ReleaseClaimAsync(
        ScimAsyncAttempt attempt,
        DateTimeOffset due,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Counts an attempt that ended before its claim and sets the time of the next one. An operation that is no
    ///     longer in the given state stays unchanged.
    /// </summary>
    Task PostponeAsync(
        ScimAsyncAttempt attempt,
        DateTimeOffset due,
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
    ///     Records a definitive, rolled-back failure for a pending operation. Returns false and records nothing when
    ///     the operation is completed or no longer in the given state, or when one of the passed operations was
    ///     completed meanwhile, so that a later attempt decides again.
    /// </summary>
    /// <param name="attempt">The state of the operation in which the attempt failed.</param>
    /// <param name="protectedCompletion">Its protected result.</param>
    /// <param name="passed">
    ///     Transaction identifiers of the earlier Bulk parts the failure counted as failed although they are pending.
    ///     The store checks them in the transaction that records the failure.
    /// </param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task<bool> FailAsync(
        ScimAsyncAttempt attempt,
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
