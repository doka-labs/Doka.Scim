namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountAdministration<TContext>
{
    /// <summary>Lists live source users that have never been processed for this registered target, including users
    /// predating the mapping.</summary>
    public Task<IReadOnlyList<ScimAccountActivation>> PendingActivationAsync(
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

        return _store.RunObservationAsync<IReadOnlyList<ScimAccountActivation>>(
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
                        "list-pending-activation",
                        null,
                        null,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                var collation = ScimSqlCollation.Ordinal(db.Database.ProviderName);

                // WHY: The common suffix makes trailing spaces significant even on padded SQL collations.
                var targetKey = target + "|";

                return await SourceUsers(db, scope)
                    .Where(resource => !db
                        .Set<ScimAccountLink>()
                        .Any(link => link.SubjectKey == resource.StorageKey
                            && EF.Functions.Collate(link.Target + "|", collation) == targetKey))
                    .OrderBy(resource => resource.StorageKey)
                    .Take(count)
                    .Select(resource => new ScimAccountActivation(
                        scope.TenantId,
                        scope.SourceId,
                        target,
                        resource.Id,
                        mapping.Policy.Generation,
                        resource.Revision))
                    .ToListAsync(unitCancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);
    }

    /// <summary>Processes the approved source revision against the current target generation only if no link already
    /// exists.</summary>
    public Task<long> ActivateAsync(
        ScimProvisioningScope scope,
        ScimAccountActivation activation,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(activation);
        if (scope.TenantId != activation.Tenant
            || scope.SourceId != activation.Source)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotFound,
                null,
                "The selected source user is unavailable.");
        }

        return Run(
            scope,
            activation.Target,
            "activate-mapping",
            activation.UserId,
            null,
            async (db, mapping, operation, runCancellationToken) =>
            {
                Match(activation.ProposedGeneration, mapping.Policy.Generation);
                var user = await ReadSourceUserAsync(scope, activation.UserId, runCancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new ScimProtocolException(
                        ScimHttpStatusCodes.NotFound,
                        null,
                        "The selected source user is unavailable.");

                Match(activation.ResourceRevision, user.Revision);
                if (await mapping
                    .FindLinkAsync(db, scope, activation.UserId, runCancellationToken)
                    .ConfigureAwait(false) is not null)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.PreconditionFailed,
                        null,
                        "The account link has already been processed.");
                }

                var link = await mapping
                    .LinkAsync(db, scope, activation.UserId, operation, runCancellationToken)
                    .ConfigureAwait(false);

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
}
