namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    /// <summary>
    ///     Gets the search that resolves the takeover key, or null when the policy configures no takeover.
    /// </summary>
    internal IScimIdentitySearch? Search { get; init; }

    /// <summary>
    ///     Hands the account of a linked user with the same key over to a user that was never linked: ends the old
    ///     link and links the new user in the same operation, so the account always keeps a source.
    /// </summary>
    /// <returns>True when the account was taken over, false when no linked user matches the key.</returns>
    private async Task<bool> TakeOverAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimAccountLink link,
        string operation,
        ScimResourceSnapshot after,
        CancellationToken cancellationToken
    )
    {
        if (Policy.Takeover is not { } takeover
            || Search is not { } search
            || link.AccountId is not null)
        {
            return false;
        }

        var key = ScimChannelKey.Resolve(type, takeover.Key, nameof(ScimAccountPolicy.Takeover));
        if (key.Read(JsonObject.Create(after.Resource) ?? [], type) is not { } value)
        {
            return false;
        }

        if (!ScimFilterParser.TryParse(key.Filter(value), out var filter, out _))
        {
            throw new InvalidOperationException("The takeover key does not form a search filter.");
        }

        var previous = await PreviousLinkAsync(
                db,
                search,
                type,
                link,
                takeover,
                filter,
                cancellationToken)
            .ConfigureAwait(false);

        if (previous is not { AccountId: { } accountId })
        {
            return false;
        }

        var account = await AccountAsync(db, accountId, cancellationToken)
            .ConfigureAwait(false);

        await EndForTakeoverAsync(db, scope, previous, operation, cancellationToken)
            .ConfigureAwait(false);

        await AttachAsync(
                db,
                scope,
                link,
                new ScimAccountIdentity(account.Account, account.Incarnation),
                operation,
                after,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <summary>
    ///     Searches each listed inventory with <c>eq</c> on the key and returns the live link of the one match, null
    ///     for no match or a match without a live link, and fails for several matches.
    /// </summary>
    private async Task<ScimAccountLink?> PreviousLinkAsync(
        TContext db,
        IScimIdentitySearch search,
        ScimResourceTypeDefinition type,
        ScimAccountLink link,
        ScimAccountTakeover takeover,
        ScimFilter filter,
        CancellationToken cancellationToken
    )
    {
        List<(ScimAccountInventory Inventory, string UserId)> matches = [];
        foreach (var inventory in takeover.Inventories)
        {
            // WHY: Three results tell the writing user and two others apart, which is all the decision needs.
            var page = await search
                .SearchAsync(
                    new ScimIdentitySearchRequest(
                        new ScimProvisioningScope(inventory.Tenant, inventory.Source, link.LastActor),
                        type,
                        filter,
                        null,
                        false,
                        1,
                        3,
                        false,
                        null,
                        static (_, _) => true,
                        null),
                    cancellationToken)
                .ConfigureAwait(false);

            matches.AddRange(
                page
                    .Resources
                    .Where(match => match.Id != link.UserId
                        || inventory.Tenant != link.Tenant
                        || inventory.Source != link.Source)
                    .Select(match => (inventory, match.Id)));
        }

        if (matches.Count > 1)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                ScimErrorKeywords.Uniqueness,
                "The takeover key matches several users; the account cannot be handed over.");
        }

        if (matches.Count == 0)
        {
            return null;
        }

        var (owner, userId) = matches[0];
        var resource = ScimIdentityReservation.KeyFor(owner.Tenant, owner.Source, userId);
        var previous = await FindTrackedAsync(
                db.Set<ScimAccountLink>(),
                ScimIdentityReservation.KeyFor(Policy.Target, owner.Tenant, resource),
                cancellationToken)
            .ConfigureAwait(false);

        return previous is not null && Bound(previous)
            ? previous
            : null;
    }

    /// <summary>
    ///     Ends the old link of a takeover without a projection of its own: withdraws its rights and suppresses its
    ///     automatic relinking. The following link of the new user projects the account once.
    /// </summary>
    private async Task EndForTakeoverAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountLink previous,
        string operation,
        CancellationToken cancellationToken
    )
    {
        EnsureGeneration(previous.Generation, previous.PolicyFingerprint);
        foreach (var right in await RowsAsync(db, previous, cancellationToken)
            .ConfigureAwait(false))
        {
            Remove(db, right);
        }

        previous.Detached = true;
        previous.EndedUtcTicks = _clock.GetUtcNow()
            .UtcTicks;

        previous.LastActor = scope.ActorId;
        previous.LastOperation = operation;
        previous.Revision = checked(previous.Revision + 1);
        Approve(db, previous);
    }
}
