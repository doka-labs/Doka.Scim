namespace Doka.AspNetCore.Scim.Events;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ScimCommittedEventPreparer : IScimPublicationPreparer
{
    private readonly ScimChannelRegistry? _channels;
    private readonly TimeProvider _clock;
    private readonly IDataProtectionProvider _protection;
    private readonly IScimPublicationSubscriptions? _subscriptions;

    // WHY: AddScimProvider registers the preparer on every host. The subscriptions are taken from the registered
    // ones, the last of which the container would resolve, so that a host without any still builds the store.
    public ScimCommittedEventPreparer(
        IEnumerable<IScimPublicationSubscriptions> subscriptions,
        ScimFeatureActivation features,
        IDataProtectionProvider protection,
        TimeProvider clock,
        IServiceProvider services
    )
    {
        _channels = ScimChannelRegistry.Of(services);
        _subscriptions = features.Publishes
            ? subscriptions.LastOrDefault()
            : null;

        _protection = protection;
        _clock = clock;
    }

    public bool IsActive => _subscriptions is not null;

    public async Task<IReadOnlyList<ScimPreparedPublication>> PrepareAsync(
        ScimPublicationChange change,
        ScimPublicationState state,
        CancellationToken cancellationToken
    )
    {
        if (_subscriptions is null)
        {
            return [];
        }

        var targets = await _subscriptions
            .ResolveSubscriptionsAsync(change, cancellationToken)
            .ConfigureAwait(false);

        var results = new List<ScimPreparedPublication>(targets.Count);

        // WHY: Index access avoids the enumerator behind the list interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (!change.SharesInventoryWith(target.Grant.Feed.Scope)
                || string.IsNullOrEmpty(target.Agreement)
                || !Enum.IsDefined(target.Mode))
            {
                throw new InvalidOperationException(
                    "The selected SET publication contract is invalid for this inventory.");
            }

            var view = change;
            var recipientState = state;
            if (_channels is not null)
            {
                if (_channels.ForFeed(change, state, target) is not { } channel)
                {
                    continue;
                }

                (view, recipientState, target) = channel;
            }

            await AddAsync(view, recipientState, target, results)
                .ConfigureAwait(false);
        }

        return results;
    }

    /// <summary>Adds the lifecycle and provisioning publications of one target to the results.</summary>
    private async Task AddAsync(
        ScimPublicationChange change,
        ScimPublicationState state,
        ScimPublicationTarget target,
        List<ScimPreparedPublication> results
    )
    {
        var grant = target.Grant;
        var subject = "/" + change.Type.Endpoint.Trim('/') + "/" + Uri.EscapeDataString(change.Id);
        var subjectPolicy = ScimOutboundSubject.Bind(grant.EventPolicy, change.Type, grant.Feed.Scope, target);
        var paths = change
            .ChangedPaths
            .Where(target.AllowsChangedPath)
            .ToArray();

        if (Lifecycle(target, state) is { } lifecycle)
        {
            var transition = ScimSecurityEvents.Transition(
                lifecycle
                    ? ScimEventUris.Activate
                    : ScimEventUris.Deactivate);

            results.Add(
                await ScimPublicationSeal
                        .SealAsync(
                            grant,
                            target.Agreement,
                            [],
                            change.Transaction,
                            target.ConfirmedLifecycle is null
                                ? change.Occurred
                                : null,
                            subject,
                            transition,
                            _protection,
                            _clock,
                            subjectPolicy)
                        .ConfigureAwait(false) with
                    {
                        Prerequisites = target.Prerequisites,
                        LifecycleEffect = target.ConfirmedLifecycle is { } effect
                            ? KeyValuePair.Create(effect.EffectRevision, effect.Active)
                            : null,
                    });
        }

        var events = Events(change, state, target, paths);
        if (events is null)
        {
            results.Add(Unrepresentable(change, target, paths));

            return;
        }

        results.Add(
            await ScimPublicationSeal
                    .SealAsync(
                        grant,
                        target.Agreement,
                        paths,
                        change.Transaction,
                        change.Occurred,
                        subject,
                        events,
                        _protection,
                        _clock,
                        subjectPolicy)
                    .ConfigureAwait(false) with
                {
                    Prerequisites = target.Prerequisites,
                    CreatedResource = change.Method == ScimHttpMethods.Post
                        ? change.Id
                        : null,
                });
    }

    /// <summary>
    ///     Gets the activation state that a lifecycle event announces for the target, or null when it announces
    ///     none: a confirmed lifecycle takes precedence over a coupled change of the active attribute.
    /// </summary>
    private static bool? Lifecycle(
        ScimPublicationTarget target,
        ScimPublicationState state
    )
    {
        var lifecycle = target switch
        {
            { ConfirmedLifecycle: { } proof } => proof.Active,
            { CoupleActive: true } => state.ChangedActive(),
            _ => null,
        };

        if (target.ConfirmedLifecycle is { } confirmed)
        {
            ArgumentException.ThrowIfNullOrEmpty(confirmed.EffectRevision);
        }

        return lifecycle;
    }

    /// <summary>
    ///     Builds the provisioning events of the change in the target's mode, or returns null when the change has
    ///     no representation the target may receive.
    /// </summary>
    private static JsonObject? Events(
        ScimPublicationChange change,
        ScimPublicationState state,
        ScimPublicationTarget target,
        string[] paths
    )
    {
        if (change.Method == ScimHttpMethods.Delete)
        {
            return ScimSecurityEvents.Transition(ScimEventUris.Delete);
        }

        var grant = target.Grant;
        JsonObject? events = null;
        if (target.Mode != ScimPublicationMode.Notice)
        {
            var projection = new ScimResourceProjection(change.Type, target.AllowsSchema, target.AllowsField);
            var full = state.Full(change, target.Recipient ?? grant.Feed.Scope, projection, target.AllowsChangedPath);

            if (full is not null)
            {
                events = ScimSecurityEvents.TryProvisioning(change.Method, null, full, null, grant.EventPolicy);
            }
        }

        if (events is null
            && target.Mode != ScimPublicationMode.Full
            && paths.Length > 0)
        {
            events = ScimSecurityEvents.TryProvisioning(change.Method, paths, null, null, grant.EventPolicy);
        }

        return events;
    }

    private static ScimPreparedPublication Unrepresentable(
        ScimPublicationChange change,
        ScimPublicationTarget target,
        string[] paths
    )
    {
        if (target.RequireRepresentableBeforeCommit)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The required event representation is unavailable.");
        }

        return new ScimPreparedPublication(
            target.Grant.Feed,
            null,
            null,
            null,
            "unrepresentable",
            paths,
            target.Agreement)
        {
            Prerequisites = target.Prerequisites,
            CreatedResource = change.Method == ScimHttpMethods.Post
                ? change.Id
                : null,
        };
    }
}
