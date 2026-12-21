namespace Doka.Scim.Accounts;

// WHY: The service container creates the host.
[UsedImplicitly]
public sealed class ApplicationAccountHost : IScimAccountHost<AccountContext>
{
    private readonly ScimProfileProjection<ApplicationAccount> _profile;

    public ApplicationAccountHost(
        ScimProfileProjection<ApplicationAccount> profile
    )
    {
        _profile = profile;
    }

    public async Task<ScimAccountIdentity?> ResolveAsync(
        AccountContext db,
        ScimProvisioningScope scope,
        string target,
        string userId,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, target);
        var account = await BySourceAsync(db, userId, cancellationToken);
        if (account is null)
        {
            account = new ApplicationAccount
            {
                Id = Guid
                    .NewGuid()
                    .ToString("N"),
                Incarnation = Guid
                    .NewGuid()
                    .ToString("N"),
                ScimId = userId,
            };

            db.Accounts.Add(account);
        }

        return new ScimAccountIdentity(account.Id, account.Incarnation);
    }

    public async Task<ScimLocalAccount> ReadAsync(
        AccountContext db,
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity account,
        CancellationToken cancellationToken
    )
    {
        var local = await RequireAccountAsync(db, scope, target, account, cancellationToken);

        return new ScimLocalAccount(
            local.AdministrativeActive,
            local.SecurityLocked,
            db.Entry(local)
                .State
            == EntityState.Added);
    }

    public Task AuthorizeAsync(
        AccountContext db,
        ScimProvisioningScope scope,
        string target,
        string operation,
        string? userId,
        ScimAccountIdentity? account,
        CancellationToken cancellationToken
    ) => throw new UnauthorizedAccessException("Administrative account operations require a separate host grant.");

    public async Task ApplyAsync(
        AccountContext db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    )
    {
        var account = await RequireAccountAsync(db, scope, projection.Target, projection.Account, cancellationToken);
        account.ProfileLinked = projection.RemainingLinks > 0;
        foreach (var effect in projection.ProfileFields)
        {
            // WHY: A name the application owns stays as the application set it.
            if (effect.Destination == nameof(ApplicationAccount.Name)
                && account.NameOwnedLocally)
            {
                continue;
            }

            _profile.ApplyEffect(account, effect, static (_, _) => { });
        }

        if (projection.HandoverStatus is { } handover)
        {
            account.AdministrativeActive = handover;
        }

        if (projection.EffectiveActive is { } active)
        {
            account.EffectiveActive = active;
        }

        if (projection.RemoveProviderRights.Contains("reader", StringComparer.Ordinal))
        {
            account.ScimReader = false;
        }

        if (projection.AddProviderRights.Contains("reader", StringComparer.Ordinal))
        {
            account.ScimReader = true;
        }
    }

    private static void Demand(
        ScimProvisioningScope scope,
        string target
    )
    {
        if (scope.TenantId is not (AccountQuickstart.Tenant or AccountQuickstart.PartnerTenant)
            || scope.SourceId != AccountQuickstart.Source
            || scope.ActorId != AccountQuickstart.Actor
            || target != AccountQuickstart.Target)
        {
            throw new UnauthorizedAccessException("Application account access denied.");
        }
    }

    private static async Task<ApplicationAccount?> BySourceAsync(
        AccountContext db,
        string id,
        CancellationToken cancellationToken
    )
    {
        var local = db.Accounts.Local.SingleOrDefault(account => account.ScimId == id);
        if (local is not null)
        {
            var current = await RefreshAsync(db, local, cancellationToken);
            if (current?.ScimId == id)
            {
                return current;
            }
        }

        var candidate = await db
            .Accounts
            .AsTracking()
            .SingleOrDefaultAsync(account => account.ScimId == id, cancellationToken);

        return candidate?.ScimId == id
            ? candidate
            : null;
    }

    private static async Task<ApplicationAccount?> RefreshAsync(
        AccountContext db,
        ApplicationAccount account,
        CancellationToken cancellationToken
    )
    {
        var entry = db.Entry(account);

        // WHY: Unchanged values can predate the current transaction. Added and modified values belong to this unit of
        // work.
        if (entry.State == EntityState.Unchanged)
        {
            await entry.ReloadAsync(cancellationToken);
        }

        return entry.State is EntityState.Deleted or EntityState.Detached
            ? null
            : account;
    }

    private static async Task<ApplicationAccount> RequireAccountAsync(
        AccountContext db,
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity identity,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, target);
        var tracked = db.Accounts.Local.FindEntry(identity.Key);
        var account = tracked is null
            ? await db.Accounts.FindAsync([identity.Key], cancellationToken)
            : await RefreshAsync(db, tracked.Entity, cancellationToken);

        return account?.Incarnation == identity.Incarnation
            ? account
            : throw new UnauthorizedAccessException("Unknown account incarnation.");
    }
}
