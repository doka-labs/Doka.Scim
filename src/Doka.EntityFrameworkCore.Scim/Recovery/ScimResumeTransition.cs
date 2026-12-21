namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimResumeTransition.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimResumeTransition : IScimResumeState, IScimStorageMetadata
{
    internal ScimResumeTransition(
        string id,
        string part,
        string actor
    )
    {
        Id = id;
        Part = part;
        Actor = actor;
    }

    internal string Id { get; init; }
    internal string Part { get; init; }
    internal string Actor { get; init; }
    internal string? Blocker { get; init; }
    internal string? Receipt { get; init; }
    internal long Revision { get; init; }
    internal long ChangedAt { get; init; }
    internal ScimResumeState State { get; init; }
}
