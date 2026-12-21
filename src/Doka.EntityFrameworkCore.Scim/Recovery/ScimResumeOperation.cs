namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimResumeOperation.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimResumeOperation : IScimResumeState, IScimStorageMetadata
{
    internal ScimResumeOperation(
        string id,
        string intentDigest,
        string actor,
        string reason
    )
    {
        Id = id;
        IntentDigest = intentDigest;
        Actor = actor;
        Reason = reason;
    }

    internal string Id { get; init; }
    internal string IntentDigest { get; init; }
    internal string Actor { get; init; }
    internal string Reason { get; init; }
    internal long AcceptedAt { get; init; }
}
