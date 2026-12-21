namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimAccountRight.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimAccountRight : IScimAccountState, IScimStorageMetadata
{
    internal ScimAccountRight(
        string id,
        string linkId,
        string accountId,
        string groupId,
        string mappingId,
        string right
    )
    {
        Id = id;
        LinkId = linkId;
        AccountId = accountId;
        GroupId = groupId;
        MappingId = mappingId;
        Right = right;
    }

    internal string Id { get; init; }
    internal string LinkId { get; init; }
    internal string AccountId { get; init; }
    internal string GroupId { get; init; }
    internal string MappingId { get; init; }
    internal string Right { get; init; }
    internal bool Direct { get; set; }
    internal long Generation { get; set; }
    internal long LinkRevision { get; set; }
}
