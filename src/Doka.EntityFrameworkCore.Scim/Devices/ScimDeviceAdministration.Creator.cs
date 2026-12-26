namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceAdministration<TContext>
{
    /// <summary>Applies an authorized retirement or correction to creator-derived grants only.
    /// Hosts opt in by registering the lifecycle authority and supplying a verified decision.</summary>
    public async Task ReconcileCreatorAsync(
        ScimProvisioningScope scope,
        ScimDeviceCreatorDecision decision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.Creator);
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.Incarnation);
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.Evidence);
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.PolicyGeneration);
        if (decision.ExpectedRevision < 0
            || decision.Revision <= decision.ExpectedRevision)
        {
            throw new ArgumentOutOfRangeException(nameof(decision));
        }

        var authority = _services.GetService<IScimDeviceCreatorLifecycleAuthority>();
        if (authority is null
            || !await authority
                .AuthorizeAsync(scope, decision, cancellationToken)
                .ConfigureAwait(false))
        {
            throw Denied();
        }

        var creator = ScimDeviceGrants.ActorKey(scope, decision.Creator);
        var administrator = ScimDeviceGrants.ActorKey(scope, scope.ActorId);
        await _store
            .EnsurePolicyFenceAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        await _store
            .RunProfileMutationAsync(
                scope,
                (session, unitCancellationToken) => ReconcileCreatorInSessionAsync(
                    session,
                    scope,
                    decision,
                    authority,
                    creator,
                    administrator,
                    unitCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> ReconcileCreatorInSessionAsync(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        ScimDeviceCreatorDecision decision,
        IScimDeviceCreatorLifecycleAuthority authority,
        string creator,
        string administrator,
        CancellationToken cancellationToken
    )
    {
        var db = _store.Context;
        await AuthorizeCreatorDecisionAsync(session, scope, decision, authority, cancellationToken)
            .ConfigureAwait(false);

        var hold = await db
            .Set<ScimDeviceCreatorHold>()
            .AsTracking()
            .SingleOrDefaultAsync(row => row.ActorKey == creator, cancellationToken)
            .ConfigureAwait(false);

        if (hold is not null
            && hold.Incarnation == decision.Incarnation
            && hold.Revision == decision.Revision
            && hold.Paused == decision.PermanentlyRetired
            && hold.Evidence == decision.Evidence
            && hold.PolicyGeneration == decision.PolicyGeneration)
        {
            return false;
        }

        if ((hold?.Revision ?? 0L) != decision.ExpectedRevision
            || (hold is not null && hold.Incarnation != decision.Incarnation)
            || (!decision.PermanentlyRetired && hold?.Paused != true))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The creator lifecycle decision is stale.");
        }

        var changed = (hold?.Paused ?? false) != decision.PermanentlyRetired;
        hold = RecordHold(session, hold, creator, administrator, decision);
        if (!changed)
        {
            return true;
        }

        var affected = await CreatorDerivedGrantsAsync(creator, cancellationToken)
            .ConfigureAwait(false);

        var auditReason = JsonSerializer.Serialize(
            new
            {
                creator,
                decision.Incarnation,
                decision.Revision,
                decision.Evidence,
                decision.PermanentlyRetired,
            });

        foreach (var actor in affected.GroupBy(row => row.ActorKey, StringComparer.Ordinal))
        {
            var generation = await db
                    .Set<ScimDeviceGrantGeneration>()
                    .AsTracking()
                    .SingleOrDefaultAsync(row => row.ActorKey == actor.Key, cancellationToken)
                    .ConfigureAwait(false)
                ?? db.Add(new ScimDeviceGrantGeneration(actor.Key))
                    .Entity;

            RecordCreatorChanges(
                session,
                generation,
                actor,
                hold,
                administrator,
                decision,
                auditReason);
        }

        return true;
    }

    /// <summary>Authorizes the decision now and again when the session commits.</summary>
    private static async Task AuthorizeCreatorDecisionAsync(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        ScimDeviceCreatorDecision decision,
        IScimDeviceCreatorLifecycleAuthority authority,
        CancellationToken cancellationToken
    )
    {
        if (!await authority
            .AuthorizeAsync(scope, decision, cancellationToken)
            .ConfigureAwait(false))
        {
            throw Denied();
        }

        session.AddCommitCheck(async commitCancellationToken =>
        {
            if (!await authority
                .AuthorizeAsync(scope, decision, commitCancellationToken)
                .ConfigureAwait(false))
            {
                throw Denied();
            }
        });
    }

    /// <summary>Returns every active basis derived from the creator.</summary>
    private Task<List<ScimDeviceGrantBasis>> CreatorDerivedGrantsAsync(
        string creator,
        CancellationToken cancellationToken
    ) => _store
        .Context
        .Set<ScimDeviceGrantBasis>()
        .AsNoTracking()
        .Where(row => row.CreatorDerived && !row.Paused && row.BasisKey == creator)
        .OrderBy(row => row.ActorKey)
        .ThenBy(row => row.StorageKey)
        .ToListAsync(cancellationToken);

    private ScimDeviceCreatorHold RecordHold(
        ScimCreateSession session,
        ScimDeviceCreatorHold? hold,
        string creator,
        string administrator,
        ScimDeviceCreatorDecision decision
    )
    {
        var db = _store.Context;
        hold ??= db.Add(
                new ScimDeviceCreatorHold(
                    creator,
                    decision.Incarnation,
                    decision.Evidence,
                    decision.PolicyGeneration,
                    administrator))
            .Entity;

        hold.Paused = decision.PermanentlyRetired;
        hold.Revision = decision.Revision;
        hold.DecidedBy = administrator;
        hold.UtcTicks = _store.Clock.GetUtcNow()
            .UtcTicks;

        hold.Evidence = decision.Evidence;
        hold.PolicyGeneration = decision.PolicyGeneration;
        db.ChangeTracker.DetectChanges();
        session.Approve(db.Entry(hold));

        return hold;
    }

    /// <summary>Records one audited grant change per affected grant of an actor and advances its generation.</summary>
    private void RecordCreatorChanges(
        ScimCreateSession session,
        ScimDeviceGrantGeneration generation,
        IGrouping<string, ScimDeviceGrantBasis> actor,
        ScimDeviceCreatorHold hold,
        string administrator,
        ScimDeviceCreatorDecision decision,
        string auditReason
    )
    {
        var db = _store.Context;
        foreach (var grant in actor)
        {
            generation.Revision = checked(generation.Revision + 1);
            session.Approve(
                db.Add(
                    new ScimDeviceGrantChange(
                        actor.Key,
                        grant.StorageKey,
                        administrator,
                        decision.PolicyGeneration,
                        auditReason)
                    {
                        Revision = generation.Revision,
                        Paused = hold.Paused,
                        UtcTicks = hold.UtcTicks,
                        Operations = (grant.Read
                                ? ScimDeviceDelegatedOperations.Read
                                : 0)
                            | (grant.Patch
                                ? ScimDeviceDelegatedOperations.Patch
                                : 0)
                            | (grant.Replace
                                ? ScimDeviceDelegatedOperations.Replace
                                : 0)
                            | (grant.Delete
                                ? ScimDeviceDelegatedOperations.Delete
                                : 0),
                    }));
        }

        db.ChangeTracker.DetectChanges();
        session.Approve(db.Entry(generation));
    }
}
