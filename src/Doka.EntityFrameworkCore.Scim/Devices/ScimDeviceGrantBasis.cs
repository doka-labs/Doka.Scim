namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Storage identity for one issuer's independent method grants on one resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeviceGrantBasis : IScimStorageMetadata
{
    internal ScimDeviceGrantBasis(
        string storageKey,
        string actorKey,
        string basisKey
    )
    {
        StorageKey = storageKey;
        ActorKey = actorKey;
        BasisKey = basisKey;
    }

    internal string StorageKey { get; init; }
    internal string ActorKey { get; init; }
    internal string BasisKey { get; init; }
    internal bool CreatorDerived { get; init; }
    internal bool Read { get; set; }
    internal bool Replace { get; set; }
    internal bool Patch { get; set; }
    internal bool Delete { get; set; }
    internal bool Paused { get; set; }
}
