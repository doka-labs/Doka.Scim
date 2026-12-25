namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Checks and manages source-isolated Entra binding activation in the central writer transaction.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class EfScimEntraProfiles<TContext> : IScimEntraProfileVerifier
    where TContext : DbContext
{
    private readonly IScimEntraProfileAuthority? _authority;
    private readonly EfScimStore<TContext> _store;

    /// <summary>Creates the binding administration on the store of the host.</summary>
    /// <param name="store">The store whose transaction carries every change.</param>
    /// <param name="authority">
    ///     Decides who may manage a binding. Without it every management operation returns HTTP 403.
    /// </param>
    public EfScimEntraProfiles(
        EfScimStore<TContext> store,
        IScimEntraProfileAuthority? authority = null
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _authority = authority;
    }

    /// <inheritdoc />
    public async Task EnsureActiveAsync(
        ScimProvisioningScope scope,
        string connectionId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        await ScimEntraBindingState
            .RequireRequestedAsync(_store.Context, scope.WithEntraConnection(connectionId), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Checks an authorized administration binding's current activation without modifying its
    /// inventory.</summary>
    public async Task<bool> IsActiveAsync(
        ScimProvisioningScope scope,
        string connectionId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(connectionId);
        Authorize(scope, connectionId);
        var bindings = await ScimEntraBindingState
            .ActiveAsync(_store.Context, scope, cancellationToken)
            .ConfigureAwait(false);

        Authorize(scope, connectionId);

        return ScimEntraBindingState.Contains(bindings, connectionId);
    }

    /// <summary>Reads the current configuration revision after authorizing management of this connection.</summary>
    public async Task<long> GetRevisionAsync(
        ScimProvisioningScope scope,
        string connectionId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(connectionId);
        Authorize(scope, connectionId);
        var key = ScimEntraBindingState.Key(scope);
        var revision = await _store
            .Context
            .Set<ScimEntraBindingState>()
            .AsNoTracking()
            .Where(row => row.StorageKey == key)
            .Select(row => row.Revision)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        Authorize(scope, connectionId);

        return revision;
    }

    /// <summary>Atomically checks the entire inventory before enabling a connection. Deactivation retains the inventory
    /// and other bindings.</summary>
    public async Task<ScimEntraChange> ChangeAsync(
        ScimProvisioningScope scope,
        string connectionId,
        long expectedRevision,
        bool enable,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(connectionId);
        var grant = Authorize(scope, connectionId);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedRevision);
        if (enable && expectedRevision == 0)
        {
            await _store
                .EnsurePolicyFenceAsync(scope, cancellationToken)
                .ConfigureAwait(false);
        }

        return await _store
            .RunProfileMutationAsync(
                scope,
                async (session, unitCancellationToken) =>
                {
                    session.BeforeCommit += () => Authorize(scope, connectionId);
                    var db = _store.Context;
                    var inventory = ScimEntraBindingState.Key(scope);
                    var state = await db
                        .Set<ScimEntraBindingState>()
                        .AsTracking()
                        .SingleOrDefaultAsync(row => row.StorageKey == inventory, unitCancellationToken)
                        .ConfigureAwait(false);

                    var revision = state?.Revision ?? 0;
                    if (revision != expectedRevision)
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.PreconditionFailed,
                            null,
                            "The compatibility configuration has changed.");
                    }

                    var bound = (state?.Bindings ?? "")
                        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .ToHashSet(StringComparer.Ordinal);

                    var key = ScimEntraBindingState.Binding(connectionId);
                    if (bound.Contains(key) == enable)
                    {
                        return new ScimEntraChange(true, revision, []);
                    }

                    if (enable)
                    {
                        var conflicts = await ScimEntraRules
                            .CheckInventoryAsync(db, scope, grant, unitCancellationToken)
                            .ConfigureAwait(false);

                        if (conflicts is not null)
                        {
                            return new ScimEntraChange(false, revision, conflicts);
                        }

                        bound.Add(key);
                    }
                    else
                    {
                        bound.Remove(key);
                    }

                    var target = state ?? new ScimEntraBindingState(inventory);
                    target.Bindings = string.Join(' ', bound.Order(StringComparer.Ordinal));
                    target.Revision = checked(revision + 1);
                    if (state is null)
                    {
                        session.Approve(db.Add(target));
                    }
                    else
                    {
                        db
                            .Entry(target)
                            .DetectChanges();

                        session.Approve(db.Entry(target));
                    }

                    return new ScimEntraChange(true, target.Revision, []);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private IScimEntraProfileAuthority Authorize(
        ScimProvisioningScope scope,
        string connectionId
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        if (_authority is null
            || !_authority.CanManage(scope, connectionId))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "Compatibility administration is unauthorized.");
        }

        return _authority;
    }
}
