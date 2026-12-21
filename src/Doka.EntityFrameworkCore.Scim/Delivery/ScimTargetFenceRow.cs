namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimTargetFenceRow.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimTargetFenceRow : IScimStorageMetadata
{
    internal ScimTargetFenceRow(
        string id
    )
    {
        Id = id;
    }

    internal string Id { get; init; }
    internal long Sequence { get; set; }
    internal Guid Incarnation { get; set; }
}
