namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimRecoveryRecord.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimRecoveryRecord : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimRecoveryRecord(
        string id,
        string stream,
        string pipeline,
        string first,
        string last,
        string impactMessage,
        string policyRevision
    )
    {
        Id = id;
        Stream = stream;
        Pipeline = pipeline;
        First = first;
        Last = last;
        ImpactMessage = impactMessage;
        PolicyRevision = policyRevision;
    }

    internal string Id { get; init; }
    internal string Stream { get; init; }
    internal string Pipeline { get; init; }
    internal string First { get; init; }
    internal string Last { get; set; }
    internal string ImpactMessage { get; set; }
    internal string PolicyRevision { get; set; }
    internal ScimTargetImpact Impact { get; set; }
    internal long FirstDetected { get; set; }
    internal string? IncidentId { get; set; }
    internal long LastNotifiedSequence { get; set; }
    internal long NoticeRevision { get; set; }
    internal long? NextEscalation { get; set; }
    internal bool Escalated { get; set; }
    internal string? RequestedBy { get; set; }
    internal string? RequestedPolicy { get; set; }
    internal long? RequestedAt { get; set; }
    internal bool ManualGrant { get; set; }
    internal bool Pending { get; set; }
    internal long Due { get; set; }
    internal string? Claim { get; set; }
    internal int Attempts { get; set; }
    internal long? FirstAttempt { get; set; }
    internal long? Finished { get; set; }
    internal long? Cleared { get; set; }
    internal string? Evidence { get; set; }
    internal string? LastObstacle { get; set; }
    internal string? Incarnation { get; set; }
    internal ScimRepairMethod Method { get; set; }
    internal long Version { get; set; }
}
