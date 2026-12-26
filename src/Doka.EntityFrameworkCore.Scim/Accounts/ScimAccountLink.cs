namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimAccountLink.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimAccountLink : IScimAccountState, IScimStorageMetadata
{
    internal ScimAccountLink(
        string id,
        string subjectKey,
        string tenant,
        string source,
        string userId,
        string target,
        string lastActor,
        string lastOperation
    )
    {
        Id = id;
        SubjectKey = subjectKey;
        Tenant = tenant;
        Source = source;
        UserId = userId;
        Target = target;
        LastActor = lastActor;
        LastOperation = lastOperation;
    }

    internal string Id { get; init; }
    internal string SubjectKey { get; init; }
    internal string Tenant { get; init; }
    internal string Source { get; init; }
    internal string UserId { get; init; }
    internal string Target { get; init; }
    internal string? AccountId { get; set; }
    internal bool Detached { get; set; }
    internal bool Deleted { get; set; }
    internal ScimAccountPauseReason PauseReason { get; set; }
    internal bool? Active { get; set; }
    internal long SourceRevision { get; set; }
    internal long Revision { get; set; }
    internal long Generation { get; set; }
    internal string PolicyFingerprint { get; set; } = string.Empty;
    internal long? EndedUtcTicks { get; set; }
    internal string LastActor { get; set; }
    internal string LastOperation { get; set; }
    internal bool Paused => PauseReason != ScimAccountPauseReason.None;
}
