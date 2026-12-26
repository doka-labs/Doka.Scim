namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    /// <summary>Returns the first desired status of an account that existed before its status was managed.</summary>
    private (bool Desired, ScimAccountStatusOrigin Origin) ExistingStatus(
        ScimLocalAccount state
    ) => Policy.ExistingAccountActive is { } replaced
        ? (replaced, ScimAccountStatusOrigin.ExistingAccountRule)
        : (state.AdministrativeActive, ScimAccountStatusOrigin.ExistingAccount);

    /// <summary>Takes the desired status from an attached leader link.</summary>
    /// <remarks>
    ///     An account that the provider manages already keeps its own desired status when the leader supplies no
    /// <c>active</c>. The status of the target can lag behind it or carry a local override, so it is no basis.
    /// </remarks>
    private void Lead(
        ScimAccountLink link,
        ScimAccountRecord account,
        ScimLocalAccount state,
        bool added,
        bool takeover
    )
    {
        if (link.Active is { } supplied)
        {
            account.Desire(supplied, ScimAccountStatusOrigin.SourceValue, link.SourceRevision);

            return;
        }

        if (!added
            && !takeover
            && Policy.ExistingAccountActive is { } replaced)
        {
            account.Desire(replaced, ScimAccountStatusOrigin.ExistingAccountRule, link.SourceRevision);

            return;
        }

        if (account.Desired is null)
        {
            var (desired, origin) = ExistingStatus(state);
            account.Desire(desired, origin, link.SourceRevision);

            return;
        }

        account.DesiredSourceRevision = link.SourceRevision;
        if (account.DesiredOrigin is ScimAccountStatusOrigin.SourceValue or ScimAccountStatusOrigin.Aggregated)
        {
            account.DesiredOrigin = ScimAccountStatusOrigin.Retained;
            account.DesiredGeneration = account.Generation;
        }
    }

    /// <summary>Applies the rule for a lost leader and names the ended link's last source revision.</summary>
    private void LoseLeader(
        ScimAccountRecord account,
        ScimAccountLink? leader
    )
    {
        var (desired, origin) = Policy.LostLeaderStatus is { } replaced
            ? ((bool?)replaced, ScimAccountStatusOrigin.LostLeader)
            : (account.Desired, ScimAccountStatusOrigin.RetainedAfterLostLeader);

        account.Desire(desired, origin, leader?.SourceRevision ?? account.DesiredSourceRevision);
    }

    /// <summary>
    ///     Computes the desired status of an account under the configured generation from its current links. The rule
    ///     for new accounts never applies here.
    /// </summary>
    internal ScimGenerationStatus GenerationStatus(
        ScimAccountRecord account,
        List<ScimAccountLink> links,
        ScimLocalAccount state
    )
    {
        var unchanged = new ScimGenerationStatus(
            account.Desired,
            account.DesiredOrigin,
            account.DesiredSourceRevision,
            account.DesiredGeneration,
            null,
            true);

        if (Policy.AggregateStatus is not null)
        {
            return unchanged;
        }

        if (Policy.LeadingSource is null)
        {
            return Handover(account, state);
        }

        var leader = links.SingleOrDefault(l => Bound(l) && IsLeader(l));
        if (leader?.Active is { } supplied)
        {
            return Decided(supplied, ScimAccountStatusOrigin.SourceValue, leader.SourceRevision);
        }

        if (leader is null
            && WasLed(account, links))
        {
            return account.DesiredOrigin is ScimAccountStatusOrigin.LostLeader
                    or ScimAccountStatusOrigin.RetainedAfterLostLeader
                && (Policy.LostLeaderStatus is null || Policy.LostLeaderStatus == account.Desired)
                    ? unchanged
                    : Policy.LostLeaderStatus is { } replaced
                        ? Decided(replaced, ScimAccountStatusOrigin.LostLeader, account.DesiredSourceRevision)
                        : Decided(
                            account.Desired,
                            ScimAccountStatusOrigin.RetainedAfterLostLeader,
                            account.DesiredSourceRevision);
        }

        if (account.Desired is null)
        {
            var (existing, origin) = ExistingStatus(state);

            return Decided(existing, origin, leader?.SourceRevision);
        }

        return account.DesiredOrigin is ScimAccountStatusOrigin.SourceValue or ScimAccountStatusOrigin.Aggregated
            ? Decided(account.Desired, ScimAccountStatusOrigin.Retained, leader?.SourceRevision)
            : unchanged;

        ScimGenerationStatus Decided(
            bool? desired,
            ScimAccountStatusOrigin origin,
            long? revision
        ) => new(desired, origin, revision, Policy.Generation, null, true);
    }

    /// <summary>
    ///     Gets whether a leading link decided the status of the account before. An account that only ever had other
    ///     links has lost no leader, so a new generation must not deactivate it.
    /// </summary>
    private bool WasLed(
        ScimAccountRecord account,
        List<ScimAccountLink> links
    ) => account is { StatusManaged: true, DesiredSourceRevision: not null }
        || links.Any(link => IsLeader(link) && !Bound(link));

    private ScimGenerationStatus Handover(
        ScimAccountRecord account,
        ScimLocalAccount state
    )
    {
        if (!account.StatusManaged)
        {
            return new ScimGenerationStatus(
                null,
                account.DesiredOrigin,
                account.DesiredSourceRevision,
                account.DesiredGeneration,
                null,
                false);
        }

        var handover = Policy.HandoverStatus is { } decide
            ? decide(account.Desired, state)
            : account.Desired;

        if (Policy.HandoverStatus is null
            && handover is null)
        {
            throw new InvalidOperationException("The released status mapping has no proven administrative baseline.");
        }

        return new ScimGenerationStatus(
            null,
            ScimAccountStatusOrigin.HandedOver,
            account.DesiredSourceRevision,
            Policy.Generation,
            handover,
            false);
    }
}
