namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountAdministration<TContext>
{
    /// <summary>Lists a bounded batch of live source users whose target binding has never resolved and whose mapping
    /// generation is obsolete.</summary>
    public Task<IReadOnlyList<ScimUnboundAccountTransition>> PendingUnboundGenerationAsync(
        ScimProvisioningScope scope,
        string target,
        int count,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var mapping = _mappings.Single(item => item.Policy.Covers(scope.TenantId) && item.Policy.Target == target);

        return _store.RunObservationAsync<IReadOnlyList<ScimUnboundAccountTransition>>(
            scope,
            async (session, unitCancellationToken) =>
            {
                session.BeginHostMapping();
                var db = _store.Context;
                await mapping
                    .Host
                    .AuthorizeAsync(
                        db,
                        scope,
                        target,
                        "list-pending-unbound",
                        null,
                        null,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                var collation = ScimSqlCollation.Ordinal(db.Database.ProviderName);
                var targetKey = target + "|";
                var pending = from resource in SourceUsers(db, scope)
                    join link in db
                        .Set<ScimAccountLink>()
                        .AsNoTracking() on resource.StorageKey equals link.SubjectKey
                    where EF.Functions.Collate(link.Target + "|", collation) == targetKey
                        && link.AccountId == null
                        && !link.Deleted
                        && link.Generation < mapping.Policy.Generation
                    orderby link.Id
                    select new ScimUnboundAccountTransition(
                        scope.TenantId,
                        scope.SourceId,
                        target,
                        resource.Id,
                        link.Generation,
                        mapping.Policy.Generation,
                        link.Revision,
                        resource.Revision);

                return await pending
                    .Take(count)
                    .ToListAsync(unitCancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);
    }

    /// <summary>Approves one unbound generation transition against the observed link and source revisions and
    /// reevaluates permitted automatic binding.</summary>
    /// <remarks>A successfully committed subject leaves the pending inventory even when no authorized match is
    /// found.</remarks>
    public Task<long> ReconcileUnboundAsync(
        ScimProvisioningScope scope,
        ScimUnboundAccountTransition transition,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(transition);
        if (scope.TenantId != transition.Tenant
            || scope.SourceId != transition.Source)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotFound,
                null,
                "The selected source link is unavailable.");
        }

        return Run(
            scope,
            transition.Target,
            "reconcile-unbound",
            transition.UserId,
            null,
            async (db, mapping, operation, runCancellationToken) =>
            {
                var link = await mapping
                    .FindLinkAsync(db, scope, transition.UserId, runCancellationToken)
                    .ConfigureAwait(false);

                if (link is null
                    || link.Deleted)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.NotFound,
                        null,
                        "The selected source link is unavailable.");
                }

                Match(transition.LinkRevision, link.Revision);
                Match(transition.PriorGeneration, link.Generation);
                Match(transition.ProposedGeneration, mapping.Policy.Generation);
                if (link.AccountId is not null
                    || link.Generation >= mapping.Policy.Generation)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The selected link is outside the unbound generation transition.");
                }

                var user = await ReadSourceUserAsync(scope, transition.UserId, runCancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new ScimProtocolException(
                        ScimHttpStatusCodes.NotFound,
                        null,
                        "The selected source user is unavailable.");

                Match(transition.ResourceRevision, user.Revision);
                link.Generation = mapping.Policy.Generation;
                link.PolicyFingerprint = mapping.Policy.Fingerprint;
                link.Revision = checked(link.Revision + 1);
                await ResolveApprovedAsync(
                        db,
                        scope,
                        mapping,
                        link,
                        operation,
                        user,
                        runCancellationToken)
                    .ConfigureAwait(false);

                return link.Revision;
            },
            cancellationToken);
    }

    private static async Task ResolveApprovedAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountMapping<TContext> mapping,
        ScimAccountLink link,
        string operation,
        ScimResourceSnapshot user,
        CancellationToken cancellationToken
    )
    {
        bool? active = user.Resource.TryGetProperty(ScimAttributeNames.Active, out var attribute)
            ? attribute.GetBoolean()
            : null;

        mapping.UpdateSource(link, active, user.Revision, operation, scope);
        var entry = db.Entry(link);
        entry.DetectChanges();
        db
            .GetService<ScimCreateSession>()
            .Approve(entry);

        if (!link.Detached
            || mapping.Policy.AutomaticallyRelink)
        {
            var identity = await mapping
                .Host
                .ResolveAsync(db, scope, mapping.Policy.Target, link.UserId, cancellationToken)
                .ConfigureAwait(false);

            if (identity is not null)
            {
                await mapping
                    .Host
                    .AuthorizeAsync(
                        db,
                        scope,
                        mapping.Policy.Target,
                        "link",
                        link.UserId,
                        identity,
                        cancellationToken)
                    .ConfigureAwait(false);

                await mapping
                    .AttachAsync(
                        db,
                        scope,
                        link,
                        identity,
                        operation,
                        user,
                        false,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }
}
