namespace Doka.Scim.Protocol.Delivery;

/// <summary>Minimal operational message, ordered by revision within one incident.</summary>
[PublicAPI]
public sealed record ScimIncidentNotice(
    string NoticeId,
    string IncidentId,
    long Revision,
    ScimIncidentStage Stage,
    ScimTargetImpact Impact,
    ScimTargetOperation Affected,
    DateTimeOffset FirstDetected,
    DateTimeOffset Scheduled,
    DateTimeOffset Issued,
    string PolicyRevision,
    string Reason
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimIncidentNotice);
}
