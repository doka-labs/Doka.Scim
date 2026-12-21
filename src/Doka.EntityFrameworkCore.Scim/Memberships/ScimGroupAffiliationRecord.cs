namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimGroupAffiliationRecord.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimGroupAffiliationRecord : IScimStorageMetadata
{
    internal ScimGroupAffiliationRecord(
        string inventoryDigest,
        string memberKey,
        string groupKey
    )
    {
        InventoryDigest = inventoryDigest;
        MemberKey = memberKey;
        GroupKey = groupKey;
    }

    internal string InventoryDigest { get; init; }
    internal string MemberKey { get; init; }
    internal string GroupKey { get; init; }
    internal bool Direct { get; set; }
}
