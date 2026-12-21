namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimSetFeedService
{
    /// <summary>Restores an original token under its current feed permission and first-ack recovery deadline.</summary>
    public async Task<string?> RecoverAsync(
        ClaimsPrincipal caller,
        string feedId,
        bool incoming,
        string id,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);
        ArgumentNullException.ThrowIfNull(id);

        var grant = await AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Recover, cancellationToken)
            .ConfigureAwait(false);

        var item = await _store
            .RecoverAsync(
                grant.Feed,
                incoming,
                id,
                incoming
                    ? _options.ReceiverHold
                    : _options.RecoveryWindow,
                cancellationToken)
            .ConfigureAwait(false);

        var original = item is null
            ? null
            : Open(grant, incoming, item);

        await VerifyRecoveryAccessAsync(caller, grant, cancellationToken)
            .ConfigureAwait(false);

        return original;
    }

    /// <summary>
    ///     Applies an accepted token at most once in the current host transaction after current authorization and
    ///     cryptographic verification.
    /// </summary>
    public async Task<bool> ProcessAsync(
        ClaimsPrincipal caller,
        string feedId,
        string id,
        Func<JsonElement, CancellationToken, Task<ScimSetProcessingProof>> handler,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);
        ArgumentNullException.ThrowIfNull(id);
        var grant = await AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Process, cancellationToken)
            .ConfigureAwait(false);

        return await _processing
            .ProcessAsync(
                grant.Feed,
                id,
                async (item, callbackCancellationToken) =>
                {
                    var current = await AuthorizeAsync(
                            caller,
                            feedId,
                            ScimSetFeedOperation.Process,
                            callbackCancellationToken)
                        .ConfigureAwait(false);

                    if (!current.HasSameDisclosure(grant)
                        || current.Feed.Scope.ActorId != grant.Feed.Scope.ActorId)
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.Forbidden,
                            null,
                            "The SET processing authorization changed.");
                    }

                    var claims = await VerifyAsync(current, Open(current, true, item))
                        .ConfigureAwait(false);

                    if (claims
                            .GetProperty(JwtRegisteredClaimNames.Jti)
                            .GetString()
                        != id)
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.BadRequest,
                            null,
                            "The stored token identifier is inconsistent.");
                    }

                    return await handler(claims, callbackCancellationToken)
                        .ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Records a scoped end-of-contract or explicitly accepted loss after obtaining the host's decision evidence
    ///     for this exact event.
    /// </summary>
    public async Task<bool> TerminateAsync(
        ClaimsPrincipal caller,
        string feedId,
        string id,
        Func<ScimSetFeed, ScimSetEvidence, CancellationToken, Task<ScimSetTermination?>> authorize,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(authorize);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);
        ArgumentNullException.ThrowIfNull(id);
        var grant = await AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Terminate, cancellationToken)
            .ConfigureAwait(false);

        var evidence = await _processing
            .EvidenceAsync(grant.Feed, false, id, _options.HistoryLifetime, cancellationToken)
            .ConfigureAwait(false);

        if (evidence is null
            || evidence.Acknowledged.HasValue
            || evidence.Ended.HasValue)
        {
            return false;
        }

        var decision = await authorize(grant.Feed, evidence, cancellationToken)
            .ConfigureAwait(false);

        return decision?.EventId == id
            && await _termination
                .EndAsync(grant.Feed, decision, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Returns authorized historical processing evidence under the configured retention policy.</summary>
    public async Task<ScimSetEvidence?> EvidenceAsync(
        ClaimsPrincipal caller,
        string feedId,
        bool incoming,
        string id,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);
        ArgumentNullException.ThrowIfNull(id);

        var grant = await AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Recover, cancellationToken)
            .ConfigureAwait(false);

        var evidence = await _processing
            .EvidenceAsync(grant.Feed, incoming, id, _options.HistoryLifetime, cancellationToken)
            .ConfigureAwait(false);

        await VerifyRecoveryAccessAsync(caller, grant, cancellationToken)
            .ConfigureAwait(false);

        return evidence;
    }

    private async Task VerifyRecoveryAccessAsync(
        ClaimsPrincipal caller,
        ScimSetFeedGrant grant,
        CancellationToken cancellationToken
    )
    {
        var current = await AuthorizeAsync(caller, grant.Feed.FeedId, ScimSetFeedOperation.Recover, cancellationToken)
            .ConfigureAwait(false);

        if (!current.HasSameDisclosure(grant)
            || current.Feed.Scope.ActorId != grant.Feed.Scope.ActorId)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The historical SET is unavailable under the current disclosure policy.");
        }
    }
}
