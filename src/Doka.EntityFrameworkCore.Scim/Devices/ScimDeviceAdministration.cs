namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Changes and revokes source-bound device delegations without modifying SCIM resource revisions.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class ScimDeviceAdministration<TContext> : IScimDeviceGrantRevision
    where TContext : DbContext
{
    private readonly IServiceProvider _services;
    private readonly EfScimStore<TContext> _store;

    /// <summary>Creates the administration on the store of the host.</summary>
    /// <param name="store">The store whose transaction carries every change.</param>
    /// <param name="services">
    ///     Supplies <see cref="IScimDeviceGrantAuthority" /> and <see cref="IScimDeviceCreatorLifecycleAuthority" />.
    ///     An operation whose authority is not registered is refused.
    /// </param>
    public ScimDeviceAdministration(
        EfScimStore<TContext> store,
        IServiceProvider services
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(services);
        _store = store;
        _services = services;
    }

    /// <inheritdoc />
    public async Task<string> GetAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        var actor = ScimDeviceGrants.ActorKey(scope, scope.ActorId);
        var revision = await _store
            .Context
            .Set<ScimDeviceGrantGeneration>()
            .AsNoTracking()
            .Where(row => row.ActorKey == actor)
            .Select(row => row.Revision)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return revision.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Issues or revokes one explicit actor's scoped rights. Pausing an existing grant is an explicit host
    /// action.</summary>
    public Task<long> ChangeAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string actor,
        ScimDeviceDelegatedOperations rights,
        bool paused,
        long expectedGrantGeneration,
        string reason,
        string policyGeneration,
        CancellationToken cancellationToken
    ) => ChangeGrantAsync(
        scope,
        type,
        resourceId,
        actor,
        rights,
        paused,
        expectedGrantGeneration,
        reason,
        policyGeneration,
        null,
        cancellationToken);

    /// <summary>Changes one named, host-authorized administrative ground, independent of other grounds held by this
    /// issuer or creator.</summary>
    public Task<long> ChangeAdministrativeBasisAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string actor,
        string basisId,
        ScimDeviceDelegatedOperations rights,
        bool paused,
        long expectedGrantGeneration,
        string reason,
        string policyGeneration,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basisId);

        return ChangeGrantAsync(
            scope,
            type,
            resourceId,
            actor,
            rights,
            paused,
            expectedGrantGeneration,
            reason,
            policyGeneration,
            basisId,
            cancellationToken);
    }

    private async Task<long> ChangeGrantAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string actor,
        ScimDeviceDelegatedOperations rights,
        bool paused,
        long expectedGrantGeneration,
        string reason,
        string policyGeneration,
        string? administrativeBasis,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(policyGeneration);
        if (!ScimDeviceGrants.Applies(type)
            || (rights
                & ~(ScimDeviceDelegatedOperations.Read
                    | ScimDeviceDelegatedOperations.Replace
                    | ScimDeviceDelegatedOperations.Patch
                    | ScimDeviceDelegatedOperations.Delete))
            != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rights));
        }

        var authority = _services.GetService<IScimDeviceGrantAuthority>() ?? throw Denied();
        var change = new GrantChange(
            _store,
            authority,
            scope,
            type,
            resourceId,
            actor,
            rights,
            paused,
            expectedGrantGeneration,
            reason,
            policyGeneration,
            administrativeBasis);

        await _store
            .EnsurePolicyFenceAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        return await _store
            .RunProfileMutationAsync(scope, change.ApplyAsync, cancellationToken)
            .ConfigureAwait(false);
    }

    private static ScimProtocolException Denied() => new(
        ScimHttpStatusCodes.NotFound,
        null,
        "Device grant unavailable.");
}
