namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountAdministration<TContext>
{
    /// <summary>
    ///     Erases the retained link of a deleted source User. The account, its events and the links of other Users
    ///     stay.
    /// </summary>
    /// <remarks>
    ///     The link of a User that still exists is refused with 409: a live link has an effect, and a detached one
    ///     carries the decision not to link the User again.
    /// </remarks>
    public Task EraseLinkAsync(
        ScimProvisioningScope scope,
        string target,
        string userId,
        long expectedLinkRevision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(userId);

        return Run(
            scope,
            target,
            "erase-link",
            userId,
            null,
            async (db, mapping, _, runCancellationToken) =>
            {
                var link = await mapping
                        .FindLinkAsync(db, scope, userId, runCancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new ScimProtocolException(
                        ScimHttpStatusCodes.NotFound,
                        null,
                        "The selected source link is unavailable.");

                Match(expectedLinkRevision, link.Revision);
                if (!link.Deleted)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "Only the link of a deleted source user can be erased.");
                }

                db
                    .GetService<ScimCreateSession>()
                    .Approve(db.Remove(link));

                return link.Revision;
            },
            cancellationToken);
    }

    /// <summary>
    ///     Erases the retained data of an account without a live link: its ended links, profile fields, events and
    ///     finally the account record with its local override.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Each call removes at most <paramref name="maximumRows" /> rows. Repeat it with the same revision until
    /// <see cref="ScimAccountErasure.Completed" /> is true. A detached User that still exists keeps its
    ///         detach decision and only loses the reference to the account.
    ///     </para>
    ///     <para>
    ///         The host is not called: it erases or anonymizes its own account. Resource journal and delivery
    ///         messages have their own retention. The provider forgets the account incarnation, so a later account
    ///         needs a new one.
    ///     </para>
    /// </remarks>
    public Task<ScimAccountErasure> EraseAccountAsync(
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity identity,
        long expectedTargetRevision,
        int maximumRows,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);

        return Run(
            scope,
            target,
            "erase-account",
            null,
            identity,
            async (db, mapping, _, runCancellationToken) =>
            {
                var account = await ScimAccountMapping<TContext>
                    .AccountAsync(db, mapping.AccountId(identity), runCancellationToken)
                    .ConfigureAwait(false);

                Match(expectedTargetRevision, account.Revision);
                var links = db
                    .Set<ScimAccountLink>()
                    .Where(link => link.AccountId == account.Id);

                if (await links
                    .AnyAsync(link => !link.Detached && !link.Deleted, runCancellationToken)
                    .ConfigureAwait(false))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The account still has a live link.");
                }

                return await EraseRowsAsync(db, account, links, maximumRows, runCancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);
    }

    private static async Task<ScimAccountErasure> EraseRowsAsync(
        TContext db,
        ScimAccountRecord account,
        IQueryable<ScimAccountLink> links,
        int maximumRows,
        CancellationToken cancellationToken
    )
    {
        var session = db.GetService<ScimCreateSession>();
        var removed = await ReleaseLinksAsync(db, session, links, maximumRows, cancellationToken)
            .ConfigureAwait(false);

        removed += await ScimAccountDataRemoval
            .RemoveAsync(
                db,
                session,
                db
                    .Set<ScimManagedProfileField>()
                    .Where(field => field.AccountId == account.Id)
                    .OrderBy(field => field.Id),
                maximumRows - removed,
                cancellationToken)
            .ConfigureAwait(false);

        removed += await ScimAccountDataRemoval
            .RemoveAsync(
                db,
                session,
                db
                    .Set<ScimAccountEvent>()
                    .Where(item => item.AccountId == account.Id)
                    .OrderBy(item => item.UtcTicks)
                    .ThenBy(item => item.Id),
                maximumRows - removed,
                cancellationToken)
            .ConfigureAwait(false);

        if (removed == maximumRows)
        {
            return new ScimAccountErasure(removed, false);
        }

        session.Approve(db.Remove(account));

        return new ScimAccountErasure(removed + 1, true);
    }

    /// <summary>
    ///     Removes the links of deleted Users and separates the detached links of existing Users from the
    ///     account.
    /// </summary>
    private static async Task<int> ReleaseLinksAsync(
        TContext db,
        ScimCreateSession session,
        IQueryable<ScimAccountLink> links,
        int maximumRows,
        CancellationToken cancellationToken
    )
    {
        var rows = await links
            .AsTracking()
            .OrderBy(link => link.Id)
            .Take(maximumRows)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var link in rows)
        {
            if (link.Deleted)
            {
                session.Approve(db.Remove(link));

                continue;
            }

            link.AccountId = null;
            link.Revision = checked(link.Revision + 1);
            var entry = db.Entry(link);
            entry.DetectChanges();
            session.Approve(entry);
        }

        return rows.Count;
    }
}
