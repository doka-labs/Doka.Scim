namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimResumePart.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimResumePart : IScimResumeState, IScimStorageMetadata
{
    internal ScimResumePart(
        string id,
        string operation,
        string target,
        string actor
    )
    {
        Id = id;
        Operation = operation;
        Target = target;
        Actor = actor;
    }

    internal string Id { get; init; }
    internal string Operation { get; init; }
    internal string Target { get; init; }
    internal ScimResumeState State { get; set; }
    internal string? Blocker { get; set; }
    internal string? Receipt { get; set; }
    internal long Revision { get; set; }
    internal long ChangedAt { get; set; }
    internal string Actor { get; set; }
}
