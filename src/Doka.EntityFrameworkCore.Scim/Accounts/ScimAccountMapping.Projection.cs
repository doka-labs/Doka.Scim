namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    internal Task ProjectAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountRecord account,
        string operation,
        string reason,
        bool deleting,
        CancellationToken cancellationToken
    ) => ProjectAsync(
        db,
        scope,
        account,
        operation,
        reason,
        deleting,
        ScimAccountProjectionOptions.None,
        cancellationToken);

    internal async Task ProjectAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountRecord account,
        string operation,
        string reason,
        bool deleting,
        ScimAccountProjectionOptions options,
        CancellationToken cancellationToken
    )
    {
        var key = account.Id;
        await db
            .Set<ScimAccountLink>()
            .AsTracking()
            .Where(link => link.AccountId == key)
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        await db
            .Set<ScimAccountRight>()
            .AsTracking()
            .Where(row => row.AccountId == key)
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        await ProjectTrackedAsync(
                db,
                scope,
                account,
                operation,
                reason,
                deleting,
                db.Set<ScimAccountLink>()
                    .Local,
                db.Set<ScimAccountRight>()
                    .Local,
                options,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ProjectTrackedAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountRecord account,
        string operation,
        string reason,
        bool deleting,
        LocalView<ScimAccountLink> localLinks,
        LocalView<ScimAccountRight> localRights,
        ScimAccountProjectionOptions options,
        CancellationToken cancellationToken
    )
    {
        EnsureGeneration(account.Generation, account.PolicyFingerprint);
        var (accountLinks, links, contributions) = TrackedLinks(account, localLinks, localRights);
        var identity = new ScimAccountIdentity(account.Account, account.Incarnation);
        var state = await Host
            .ReadAsync(db, scope, Policy.Target, identity, cancellationToken)
            .ConfigureAwait(false);

        var selected = SelectedRights(contributions, state);
        var now = _clock.GetUtcNow();
        var old = ScimJsonValues
            .Required<string[]>(account.ProviderRights)
            .ToHashSet(StringComparer.Ordinal);

        var (administrative, effective) = ApplyStatus(account, state, reason, options.HandoverStatus, now);
        long? previousRevision = account.Revision == 0
            ? null
            : account.Revision;

        account.Revision = checked(account.Revision + 1);
        account.ProviderRights = JsonSerializer.Serialize(selected.Order(StringComparer.Ordinal));
        var profile = await ProfileEffectsAsync(
                db,
                scope,
                account,
                reason,
                links.Values,
                options,
                cancellationToken)
            .ConfigureAwait(false);

        var changed = options.Deletion is null
            ? now
            : new DateTimeOffset(options.Deletion.ChangedUtcTicks, TimeSpan.Zero);

        var removed = old
            .Except(selected)
            .Order(StringComparer.Ordinal)
            .ToImmutableArray();

        var projection = new ScimAccountProjection(
            identity,
            Policy.Target,
            account.Revision,
            Policy.Generation,
            operation,
            account.Desired,
            effective,
            selected
                .Except(old)
                .Order(StringComparer.Ordinal)
                .ToImmutableArray(),
            removed,
            contributions,
            Marks(deleting, reason, links.Count),
            reason,
            links.Count,
            administrative,
            account.StatusOverride,
            account.OverrideExpires is { } expiry
                ? new DateTimeOffset(expiry, TimeSpan.Zero)
                : null,
            options.HandoverStatus,
            changed,
            Versions(accountLinks, operation),
            profile)
        {
            DeletionOrigin = options.Deletion is null
                ? null
                : new ScimAccountDeletionOrigin(options.Deletion.SourceId, options.Deletion.ResourceId),
            PreviousRevision = previousRevision,
            DesiredOrigin = account.DesiredOrigin,
            TransferProviderRights = TransferredRights(account, localRights, state, removed, reason, options),
        };

        RecordProjection(db, scope, account, operation, reason, changed);
        await DeliverProjectionAsync(
                db,
                scope,
                projection,
                reason,
                deleting,
                links.Count,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static ImmutableArray<ScimAccountLinkVersion> Versions(
        IEnumerable<ScimAccountLink> links,
        string operation
    ) => links
        .Where(link => Bound(link) || link.LastOperation == operation)
        .OrderBy(link => link.Id, StringComparer.Ordinal)
        .Select(link => new ScimAccountLinkVersion(link.Id, link.Revision, Bound(link)))
        .ToImmutableArray();

    /// <summary>
    ///     Returns the removed rights that the policy hands to the host. A right that another contribution still
    ///     names, for example of a paused source, or that the host suppresses, only loses its effect.
    /// </summary>
    private ImmutableArray<string> TransferredRights(
        ScimAccountRecord account,
        LocalView<ScimAccountRight> localRights,
        ScimLocalAccount state,
        ImmutableArray<string> removed,
        string reason,
        ScimAccountProjectionOptions options
    )
    {
        var transfers = options.AdvancesGeneration
            ? Policy.WithdrawnRights == ScimWithdrawnRightsRule.Transfer
            : reason == "detach" && Policy.TransferWithdrawnRightsOnDetach;

        if (!transfers
            || state.SuppressAllProviderRights)
        {
            return [];
        }

        var held = CurrentByForeignKey(localRights, nameof(ScimAccountRight.AccountId), account.Id)
            .Select(row => row.Right)
            .ToHashSet(StringComparer.Ordinal);

        return removed
            .Where(right => !held.Contains(right) && state.SuppressProviderRights?.Contains(right) != true)
            .ToImmutableArray();
    }

    private async Task<IReadOnlyList<ScimProfileFieldEffect>> ProfileEffectsAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountRecord account,
        string reason,
        IEnumerable<ScimAccountLink> links,
        ScimAccountProjectionOptions options,
        CancellationToken cancellationToken
    ) => Profile is not null
        && reason is "link" or "detach" or "delete" or "status" or "profile" or "reconcile" or "profile-override"
            ? await Profile
                .ComputeAsync(
                    db,
                    scope,
                    account,
                    links,
                    options.Incoming,
                    options.ChangedOverride,
                    false,
                    _clock.GetUtcNow(),
                    ManagerAccess,
                    cancellationToken)
                .ConfigureAwait(false)
            : [];

    /// <summary>Hands the projection to a deferred delivery or applies it through the host, with the selected rights
    /// transfer before and the owned-account deletion after the host update.</summary>
    private async Task DeliverProjectionAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        string reason,
        bool deleting,
        int linkCount,
        CancellationToken cancellationToken
    )
    {
        if (Host is IScimDeferredAccountEffects<TContext> delivery)
        {
            await delivery
                .EnqueueAsync(db, projection, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        if (projection.TransferProviderRights.Count > 0)
        {
            var owner = Host as IScimAccountOwnershipHost<TContext>
                ?? throw new InvalidOperationException(
                    "The selected rights transfer requires a host ownership adapter.");

            await owner
                .TransferRightsAsync(db, scope, projection, cancellationToken)
                .ConfigureAwait(false);
        }

        await Host
            .ApplyAsync(db, scope, projection, cancellationToken)
            .ConfigureAwait(false);

        if (deleting
            && linkCount == 0
            && Policy.DeleteOwnedAccountOnLastSource)
        {
            await StageOwnedDeletionAsync(db, scope, projection, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task StageOwnedDeletionAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    )
    {
        var owner = Host as IScimAccountOwnershipHost<TContext>
            ?? throw new InvalidOperationException("The selected local deletion requires a host ownership adapter.");

        var deleted = ScimOwnedDeletionRestriction.Deleted(db);
        if (!await owner
            .TryStageOwnedDeletionAsync(db, scope, projection, cancellationToken)
            .ConfigureAwait(false))
        {
            throw ScimOwnedDeletionRestriction.Rejected();
        }

        // WHY: The host can decide on a snapshot that predates a dependent row of another writer. The database
        // then refuses the deletion when the unit is saved, and the store needs these keys to prove that cause.
        db
            .GetService<ScimCreateSession>()
            .OwnedDeletionRestrictions
            .AddRange(ScimOwnedDeletionRestriction.Capture(db, deleted));
    }

    /// <summary>
    ///     Returns the tracked links of the account, its bound links by id and their ordered rights contributions, and
    ///     applies the policy's aggregate status.
    /// </summary>
    private (ScimAccountLink[] AccountLinks, Dictionary<string, ScimAccountLink> Links,
        ImmutableArray<ScimAccountContribution> Contributions) TrackedLinks(
            ScimAccountRecord account,
            LocalView<ScimAccountLink> localLinks,
            LocalView<ScimAccountRight> localRights
        )
    {
        var key = account.Id;
        var accountLinks = CurrentByForeignKey(localLinks, nameof(ScimAccountLink.AccountId), key)
            .ToArray();

        var links = accountLinks
            .Where(Bound)
            .ToDictionary(link => link.Id, StringComparer.Ordinal);

        var contributions = Ordered(
            CurrentByForeignKey(localRights, nameof(ScimAccountRight.AccountId), key)
                .Where(r => links.TryGetValue(r.LinkId, out var l) && !l.Paused)
                .Select(r => new ScimAccountContribution(
                    links[r.LinkId].Source,
                    links[r.LinkId].UserId,
                    r.GroupId,
                    r.MappingId,
                    r.Right,
                    r.LinkRevision,
                    r.Generation,
                    r.Direct)));

        if (Policy.AggregateStatus is { } aggregate)
        {
            var sources = links
                .Values
                .OrderBy(l => l.Source, StringComparer.Ordinal)
                .ThenBy(l => l.UserId, StringComparer.Ordinal)
                .Select(l => new ScimAccountStatusSource(l.Source, l.UserId, l.Active))
                .ToImmutableArray();

            var combined = aggregate(sources, account.Desired);
            if (combined != account.Desired
                || account.DesiredOrigin != ScimAccountStatusOrigin.Aggregated)
            {
                account.Desire(combined, ScimAccountStatusOrigin.Aggregated, null);
            }
        }

        return (accountLinks, links, contributions);
    }

    /// <summary>Clears an expired override and returns the administrative and the effective account status.</summary>
    private static (bool? Administrative, bool? Effective) ApplyStatus(
        ScimAccountRecord account,
        ScimLocalAccount state,
        string reason,
        bool? handoverStatus,
        DateTimeOffset now
    )
    {
        var expired = account.OverrideExpires is { } until && until <= now.UtcTicks;
        if (expired)
        {
            account.StatusOverride = null;
            account.OverrideExpires = null;
            account.OverrideSource = null;
            account.OverrideTenant = null;
        }

        bool? localBaseline = expired || reason == "override"
            ? state.AdministrativeActive
            : null;

        var administrative = account.StatusOverride ?? account.Desired ?? handoverStatus ?? localBaseline;
        bool? effective = administrative.HasValue
            ? !state.SecurityLocked && administrative.Value
            : null;

        return (administrative, effective);
    }

    private bool Marks(
        bool deleting,
        string reason,
        int linkCount
    )
    {
        var marker = deleting
            && (Policy.DeletionMarker == ScimAccountDeletionMarker.OnSourceDeletion
                || (Policy.DeletionMarker == ScimAccountDeletionMarker.OnFinalDeletion && linkCount == 0));

        return marker
            | (reason == "detach"
                && (Policy.DetachMarker == ScimAccountDetachMarker.OnDetach
                    || (Policy.DetachMarker == ScimAccountDetachMarker.OnFinalDetach && linkCount == 0)));
    }

    private static void RecordProjection(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountRecord account,
        string operation,
        string reason,
        DateTimeOffset changed
    )
    {
        Approve(db, account);
        Add(
            db,
            new ScimAccountEvent(
                id: Guid
                    .NewGuid()
                    .ToString("N"),
                accountId: account.Id,
                operationId: operation,
                actor: scope.ActorId,
                reason: reason)
            {
                Generation = account.Generation,
                TargetRevision = account.Revision,
                Desired = account.Desired,
                DesiredOrigin = account.DesiredOrigin,
                UtcTicks = changed.UtcTicks,
            });
    }
}
