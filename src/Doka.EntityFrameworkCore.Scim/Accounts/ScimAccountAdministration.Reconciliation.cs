namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountAdministration<TContext>
{
    /// <summary>
    ///     Re-applies current security locks, override expiry and selected rules. A new approved generation rebuilds
    ///     from
    ///     current memberships.
    /// </summary>
    public Task<long> ReconcileAsync(
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity identity,
        long expectedTargetRevision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(identity);

        return Run(
            scope,
            target,
            "reconcile",
            null,
            identity,
            (db, mapping, operation, runCancellationToken) => ReconcileInTransactionAsync(
                db,
                scope,
                mapping,
                identity,
                expectedTargetRevision,
                operation,
                runCancellationToken),
            cancellationToken);
    }

    internal static async Task<long> ReconcileInTransactionAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountMapping<TContext> mapping,
        ScimAccountIdentity identity,
        long expectedTargetRevision,
        string operation,
        CancellationToken cancellationToken
    )
    {
        var account = await ScimAccountMapping<TContext>
            .AccountAsync(db, mapping.AccountId(identity), cancellationToken)
            .ConfigureAwait(false);

        Match(expectedTargetRevision, account.Revision);
        if (account.Generation > mapping.Policy.Generation)
        {
            throw new InvalidOperationException("The selected mapping generation is obsolete.");
        }

        bool? handoverStatus = null;
        if (account.Generation < mapping.Policy.Generation)
        {
            if (mapping.Host is IScimDeferredAccountEffects<TContext> delivery
                && !await delivery
                    .IsFencedAsync(db, identity, null, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    null,
                    "The preceding target effects have not been fenced.");
            }

            if (mapping.Profile is null
                && await db
                    .Set<ScimManagedProfileField>()
                    .AnyAsync(row => row.AccountId == account.Id && row.Managed, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new InvalidOperationException(
                    "The existing profile requires an explicitly registered transition.");
            }

            account.Generation = mapping.Policy.Generation;
            var links = await db
                .Set<ScimAccountLink>()
                .AsTracking()
                .Where(l => l.AccountId == account.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var link in links)
            {
                link.Generation = account.Generation;
                db
                    .GetService<ScimCreateSession>()
                    .Approve(db.Entry(link));

                if (link is { Deleted: false, Detached: false })
                {
                    mapping.UpdateSource(link, link.Active, operation, scope);
                    await mapping
                        .RebuildRightsAsync(db, link, cancellationToken)
                        .ConfigureAwait(false);

                    db
                        .GetService<ScimCreateSession>()
                        .Approve(db.Entry(link));
                }
            }

            var current = await mapping
                .Host
                .ReadAsync(db, scope, mapping.Policy.Target, identity, cancellationToken)
                .ConfigureAwait(false);

            (account.Desired, handoverStatus, account.StatusManaged) =
                mapping.GenerationStatus(account, links, current);
        }

        await mapping
            .ProjectAsync(
                db,
                scope,
                account,
                operation,
                "reconcile",
                false,
                new ScimAccountProjectionOptions(HandoverStatus: handoverStatus),
                cancellationToken)
            .ConfigureAwait(false);

        return account.Revision;
    }
}
