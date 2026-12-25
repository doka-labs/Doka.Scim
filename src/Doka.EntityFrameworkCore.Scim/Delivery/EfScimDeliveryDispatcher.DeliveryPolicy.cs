namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    /// <summary>
    ///     Activates this configured policy by comparing the durable current revision. Old workers can no longer change
    ///     delivery state.
    /// </summary>
    public Task<bool> ActivatePolicyAsync(
        ScimProvisioningScope administrator,
        string expectedRevision,
        ScimDeliveryPolicyGrant grant,
        long? expectedGeneration,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(expectedRevision);
        ArgumentNullException.ThrowIfNull(grant);
        if (!SameInventory(administrator))
        {
            return Task.FromResult(false);
        }

        return RunTargetMutationAsync(
            administrator,
            async (session, unitCancellationToken) =>
            {
                var row = await Context
                    .Set<ScimDeliveryPolicyRow>()
                    .AsTracking()
                    .SingleOrDefaultAsync(item => item.Id == _pipeline, unitCancellationToken)
                    .ConfigureAwait(false);

                if (!grant(administrator, _profile.Target, _profile.Mapping, _profile.Kind)
                    || row is null
                    || row.Revision != expectedRevision
                    || (_profile.Generation != row.Generation && expectedGeneration != row.Generation)
                    || _profile.Generation < row.Generation
                    || (row.Revision == _options.PolicyRevision && row.Generation == _profile.Generation))
                {
                    return false;
                }

                row.Revision = _options.PolicyRevision;
                row.Generation = _profile.Generation;
                row.Fingerprint = _fingerprint;
                row.ChangedBy = administrator.ActorId;
                row.ChangedAt = _clock.GetUtcNow()
                    .UtcTicks;

                session.Approve(Context.Entry(row));

                return true;
            },
            cancellationToken);
    }

    /// <summary>
    ///     Returns whether this worker runs the stored policy of its pipeline. The first unit of a pipeline stores the
    ///     configured policy as its first revision, so every writing unit after it compares against a durable row.
    /// </summary>
    private async Task<bool> EnsureCurrentPolicyAsync(
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var row = await Context
            .Set<ScimDeliveryPolicyRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == _pipeline, cancellationToken)
            .ConfigureAwait(false);

        if (row is not null)
        {
            return row.Generation == _profile.Generation
                && row.Revision == _options.PolicyRevision
                && row.Fingerprint == _fingerprint;
        }

        session.Approve(
            Context.Add(
                new ScimDeliveryPolicyRow(
                    id: _pipeline,
                    revision: _options.PolicyRevision,
                    generation: _profile.Generation,
                    fingerprint: _fingerprint,
                    changedBy: "scim-delivery")
                {
                    ChangedAt = _clock.GetUtcNow()
                        .UtcTicks,
                }));

        return true;
    }
}
