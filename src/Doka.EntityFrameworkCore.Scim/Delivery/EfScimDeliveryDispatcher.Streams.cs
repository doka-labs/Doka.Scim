namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    /// <summary>
    ///     Reads the last sequence and resource revision the target confirmed for one object, also after its messages
    ///     were cleaned.
    /// </summary>
    /// <param name="administrator">The operator that asks.</param>
    /// <param name="resourceId">The identifier of the object, or of the account in an account projection.</param>
    /// <param name="contributionBaseSource">The base source of a private contribution, or null.</param>
    /// <param name="authority">Decides whether the operator may read the stream.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    ///     The state, or null when the operator may not read it or nothing was ever staged for the object.
    /// </returns>
    public async Task<ScimTargetStreamStatus?> InspectStreamAsync(
        ScimProvisioningScope administrator,
        string resourceId,
        string? contributionBaseSource,
        IScimTargetAdministration authority,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(resourceId);
        ArgumentNullException.ThrowIfNull(authority);
        var identity = new ScimTargetStreamKey(
            _profile.Tenant,
            _profile.Source,
            _profile.Target,
            _profile.Mapping,
            _profile.Kind,
            resourceId,
            contributionBaseSource);

        if (!SameInventory(administrator)
            || !authority.CanInspect(administrator, identity))
        {
            return null;
        }

        var key = _profile.StreamKey(resourceId, contributionBaseSource);

        return await Context
            .Set<ScimDeliveryStreamRecord>()
            .AsNoTracking()
            .Where(row => row.Id == key)
            .Select(row => new ScimTargetStreamStatus(
                identity,
                row.LastSequence,
                row.ConfirmedSequence,
                row.ConfirmedRevision,
                row.Tombstoned,
                row.RecoveryId))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
