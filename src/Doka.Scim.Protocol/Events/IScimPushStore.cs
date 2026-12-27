namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Atomically coordinates push capacity, durable backoff, ordering and completion across provider hosts.
/// </summary>
[PublicAPI]
public interface IScimPushStore
{
    /// <summary>Acquires both capacity limits together for a due releasable original.</summary>
    Task<ScimPushAttempt?> BeginAsync(
        ScimSetFeed feed,
        ScimPushPolicy policy,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Records the terminal outcome or exact next schedule, releasing only the matched physical attempt.
    /// </summary>
    Task FinishAsync(
        ScimSetFeed feed,
        ScimPushPolicy policy,
        ScimPushAttempt attempt,
        ScimPushResult result,
        DateTimeOffset? retryAfter,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Recovers an orphan only after the trusted host proves its previous physical transmission stopped.
    /// </summary>
    Task<bool> RecoverAsync(
        ScimSetFeed feed,
        ScimPushPolicy policy,
        string eventId,
        string lease,
        ScimPushStopProof proof,
        CancellationToken cancellationToken
    );

    /// <summary>Applies scoped historical or external predecessor evidence from an authorized host verifier.</summary>
    /// <remarks>
    ///     The verifier only reads. It is asked again when a concurrent unit ended the store unit before its commit.
    /// </remarks>
    Task<bool> ApplyOrderProofAsync(
        ScimSetFeed feed,
        string eventId,
        Func<ScimSetFeed, string, CancellationToken, Task<ScimPushOrderEvidence?>> verify,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Resumes a stopped delivery following a trusted repair of the precise target and policy without resetting
    ///     backoff or the attempt budget.
    /// </summary>
    /// <remarks>
    ///     The verifier only reads. It is asked again when a concurrent unit ended the store unit before its commit.
    /// </remarks>
    Task<bool> ResumeAsync(
        ScimSetFeed feed,
        string eventId,
        ScimPushPolicy policy,
        Func<ScimSetFeed, string, string, CancellationToken, Task<Guid?>> verify,
        CancellationToken cancellationToken
    );

    /// <summary>Reads scoped attempt evidence for diagnosis, persisted retry time and exact-owner recovery.</summary>
    Task<ScimPushState?> InspectAsync(
        ScimSetFeed feed,
        string eventId,
        CancellationToken cancellationToken
    );
}
