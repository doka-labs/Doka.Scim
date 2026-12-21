namespace Doka.Scim.Protocol.Events;

/// <summary>Authorized publication, receiver acceptance, original retrieval and outbound replay.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class ScimSetFeedService
{
    private readonly IScimSetFeedAuthority _authority;
    private readonly ScimSetTransportOptions _options;
    private readonly IScimSetProcessingStore _processing;
    private readonly IDataProtectionProvider _protection;
    private readonly IScimSetStore _store;
    private readonly IScimSetTerminationStore _termination;

    /// <summary>Authorized publication, receiver acceptance, original retrieval and outbound replay.</summary>
    public ScimSetFeedService(
        IScimSetFeedAuthority authority,
        IScimSetStore store,
        IScimSetProcessingStore processing,
        IScimSetTerminationStore termination,
        IDataProtectionProvider protection,
        ScimSetTransportOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(processing);
        ArgumentNullException.ThrowIfNull(termination);
        ArgumentNullException.ThrowIfNull(protection);
        ArgumentNullException.ThrowIfNull(options);

        _authority = authority;
        _store = store;
        _processing = processing;
        _termination = termination;
        _protection = protection;
        _options = options;
    }

    /// <summary>Verifies and persists a host-produced signed or nested compact token for this specific feed.</summary>
    public async Task<string> PublishAsync(
        ClaimsPrincipal caller,
        string feedId,
        string token,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);
        ArgumentNullException.ThrowIfNull(token);

        var grant = await AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Publish, cancellationToken)
            .ConfigureAwait(false);

        return await StoreAsync(grant, token, false, null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Signs and optionally encrypts an authorized event without requiring the recipient's private decryption key.
    /// </summary>
    public async Task<string> PublishAsync(
        ClaimsPrincipal caller,
        string feedId,
        string transactionId,
        string subjectUri,
        JsonObject events,
        DateTimeOffset issuedAt,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);
        ArgumentNullException.ThrowIfNull(transactionId);
        ArgumentNullException.ThrowIfNull(subjectUri);
        ArgumentNullException.ThrowIfNull(events);

        var grant = await AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Publish, cancellationToken)
            .ConfigureAwait(false);

        var signer = grant.PublisherCredentials
            ?? throw new InvalidOperationException("The publisher signing authority is unavailable.");

        var signed = ScimSetCodec.Sign(
            grant.Feed.Issuer,
            grant.Feed.Audience,
            transactionId,
            subjectUri,
            events,
            issuedAt,
            null,
            signer,
            ScimOutboundSubject.ForFeed(grant, subjectUri));

        var claims = await ScimSetCodec
            .VerifyAsync(
                signed,
                grant.Feed.Issuer,
                grant.Feed.Audience,
                grant.VerificationKey,
                grant.SigningAlgorithm,
                _options.MaximumBytes,
                grant.EventPolicy)
            .ConfigureAwait(false);

        var token = grant.Encryption?.Encrypt(signed) ?? signed;

        return await StoreVerifiedAsync(
                grant,
                token,
                false,
                claims,
                null,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Accepts a signal from an independent application outbox. Acknowledge the signal there only after this
    ///     returns its durable SET identifier.
    /// </summary>
    public async Task<string> PublishConfirmedLifecycleAsync(
        ClaimsPrincipal caller,
        string feedId,
        string signal,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);
        var grant = await AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Publish, cancellationToken)
            .ConfigureAwait(false);

        var effect = grant.ReadConfirmedEffect is null
            ? null
            : await grant
                .ReadConfirmedEffect(signal, cancellationToken)
                .ConfigureAwait(false);

        if (effect is null
            || effect.Signal != signal
            || effect.Tenant != grant.Feed.Scope.TenantId
            || effect.Source != grant.Feed.Scope.SourceId)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotFound,
                null,
                "The confirmed effect is unavailable for this feed.");
        }

        if (string.IsNullOrWhiteSpace(effect.EffectRevision)
            || string.IsNullOrWhiteSpace(effect.Application)
            || string.IsNullOrWhiteSpace(effect.Link)
            || string.IsNullOrWhiteSpace(effect.Operation)
            || string.IsNullOrWhiteSpace(effect.SubjectUri)
            || effect.ResourceRevision < 1
            || effect.LinkRevision < 1
            || effect.MappingRevision < 1
            || effect.Sequence < 1
            || effect.Occurred == default)
        {
            throw new InvalidOperationException("The application returned incomplete transition evidence.");
        }

        var acceptance = LifecycleAcceptanceStore();
        var accepted = await acceptance
            .FindAcceptedAsync(grant.Feed, effect, cancellationToken)
            .ConfigureAwait(false);

        if (accepted is not null)
        {
            return accepted;
        }

        var events = ScimSecurityEvents.Transition(
            effect.Active
                ? ScimEventUris.Activate
                : ScimEventUris.Deactivate);

        var signed = ScimSetCodec.Sign(
            grant.Feed.Issuer,
            grant.Feed.Audience,
            effect.Operation,
            effect.SubjectUri,
            events,
            (grant.EventPolicy?.Clock ?? TimeProvider.System).GetUtcNow(),
            effect.Occurred,
            grant.PublisherCredentials ?? throw new InvalidOperationException("Missing authorized event signing key."),
            ScimOutboundSubject.ForFeed(grant, effect.SubjectUri));

        var claims = await ScimSetCodec
            .VerifyAsync(
                signed,
                grant.Feed.Issuer,
                grant.Feed.Audience,
                grant.VerificationKey,
                grant.SigningAlgorithm,
                _options.MaximumBytes,
                grant.EventPolicy)
            .ConfigureAwait(false);

        var token = grant.Encryption?.Encrypt(signed) ?? signed;

        return await StoreVerifiedAsync(
                grant,
                token,
                false,
                claims,
                null,
                effect,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<ScimSetFeedGrant> AuthorizeAsync(
        ClaimsPrincipal caller,
        string feedId,
        ScimSetFeedOperation operation,
        CancellationToken cancellationToken
    )
    {
        if (caller.Identities.All(identity => !identity.IsAuthenticated))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.Unauthorized, null, "Authentication is required.");
        }

        var grant = await _authority
            .ResolveAsync(caller, feedId, operation, cancellationToken)
            .ConfigureAwait(false);

        if (grant is null
            || grant.Feed.FeedId != feedId
            || string.IsNullOrEmpty(grant.Feed.Incarnation)
            || string.IsNullOrEmpty(grant.Feed.ReceiverId)
            || string.IsNullOrEmpty(grant.Feed.Issuer)
            || string.IsNullOrEmpty(grant.Feed.Audience))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "The feed is unavailable.");
        }

        return grant;
    }
}
