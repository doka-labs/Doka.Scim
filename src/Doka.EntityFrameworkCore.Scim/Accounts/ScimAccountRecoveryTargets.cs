namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Builds revision-fenced requests for account generation changes and explicit resumption of a prior
/// link.</summary>
[PublicAPI]
public static class ScimAccountRecoveryTargets
{
    /// <summary>Uses the result of an authorized preview to identify the precise generation transition.</summary>
    public static ScimResumeTarget Reconcile(
        string target,
        ScimAccountTransition preview
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(preview);

        return new ScimResumeTarget(
            "account-projection",
            target,
            preview.Account.Key,
            preview.Account.Incarnation,
            "reconcile",
            preview.PriorGeneration,
            preview.TargetRevision,
            preview.ProposedGeneration.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Resumes only this detached link to the same existing host account incarnation.</summary>
    public static ScimResumeTarget ResumeLink(
        string target,
        string userId,
        ScimAccountLinkState link
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(link);
        if (!link.Detached
            || link.Deleted
            || link.Account is null
            || link.TargetRevision is null)
        {
            throw new ArgumentException("Expected a suspended link to an existing account.", nameof(link));
        }

        return new ScimResumeTarget(
            "account-projection",
            target,
            userId,
            link.Account.Incarnation,
            "resume-link",
            link.Revision,
            link.TargetRevision.Value,
            link.Generation.ToString(CultureInfo.InvariantCulture));
    }
}
