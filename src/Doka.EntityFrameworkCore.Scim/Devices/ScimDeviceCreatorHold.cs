namespace Doka.EntityFrameworkCore.Scim;

/// <summary>EF storage identity for a trusted lifecycle decision concerning one scoped stable creator.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeviceCreatorHold : IScimStorageMetadata
{
    internal ScimDeviceCreatorHold(
        string actorKey,
        string incarnation,
        string evidence,
        string policyGeneration,
        string decidedBy
    )
    {
        ActorKey = actorKey;
        Incarnation = incarnation;
        Evidence = evidence;
        PolicyGeneration = policyGeneration;
        DecidedBy = decidedBy;
    }

    internal string ActorKey { get; init; }
    internal string Incarnation { get; init; }
    internal long Revision { get; set; }
    internal bool Paused { get; set; }
    internal string Evidence { get; set; }
    internal string PolicyGeneration { get; set; }
    internal string DecidedBy { get; set; }
    internal long UtcTicks { get; set; }
}
