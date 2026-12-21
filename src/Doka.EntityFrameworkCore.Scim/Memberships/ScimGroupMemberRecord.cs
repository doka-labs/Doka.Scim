namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimGroupMemberRecord.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed partial class ScimGroupMemberRecord : IScimStorageMetadata
{
    internal ScimGroupMemberRecord(
        string inventoryDigest,
        string groupKey,
        string memberKey
    )
    {
        InventoryDigest = inventoryDigest;
        GroupKey = groupKey;
        MemberKey = memberKey;
    }

    internal string InventoryDigest { get; init; }
    internal string GroupKey { get; init; }
    internal string MemberKey { get; init; }
    internal int Position { get; set; }
    internal string? Value { get; set; }
    internal string? Display { get; set; }
    internal string? Reference { get; set; }
    internal string? Type { get; set; }
}
