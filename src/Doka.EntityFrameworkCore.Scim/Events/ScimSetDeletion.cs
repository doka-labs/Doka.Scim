namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
/// CLR type identity for the per-feed lock row of a subject that a delete event or a feed removal published; it
/// records whether the feed announced the deletion of the subject.
/// </summary>
[PrimaryKey(nameof(Key))]
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimSetDeletion : IScimStorageMetadata
{
    internal ScimSetDeletion() { }
    internal string Key { get; set; } = string.Empty;
    internal bool Deleted { get; set; }
}
