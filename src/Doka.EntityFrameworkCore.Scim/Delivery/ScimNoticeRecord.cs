namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimNoticeRecord.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimNoticeRecord : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimNoticeRecord(
        string id,
        string pipeline,
        string recovery,
        string incident,
        string @event,
        string policy,
        string reason
    )
    {
        Id = id;
        Pipeline = pipeline;
        Recovery = recovery;
        Incident = incident;
        Event = @event;
        Policy = policy;
        Reason = reason;
    }

    internal string Id { get; init; }
    internal string Pipeline { get; init; }
    internal string Recovery { get; init; }
    internal string Incident { get; init; }
    internal string Event { get; init; }
    internal string Policy { get; init; }
    internal string Reason { get; init; }
    internal long Number { get; init; }
    internal ScimTargetImpact Impact { get; init; }
    internal ScimIncidentStage Stage { get; init; }
    internal long FirstDetected { get; init; }
    internal long Scheduled { get; init; }
    internal long Issued { get; init; }
    internal long Due { get; set; }
    internal long? Accepted { get; set; }
    internal int Attempts { get; set; }
    internal long Version { get; set; }
    internal string? Claim { get; set; }
}
