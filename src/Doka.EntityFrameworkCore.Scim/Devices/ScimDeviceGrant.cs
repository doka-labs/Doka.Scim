namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeviceGrant.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeviceGrant : IScimStorageMetadata
{
    internal ScimDeviceGrant(
        string storageKey,
        string actorKey
    )
    {
        StorageKey = storageKey;
        ActorKey = actorKey;
    }

    internal string StorageKey { get; init; }
    internal string ActorKey { get; init; }
    internal bool Creator { get; init; }
    internal bool Read { get; set; }
    internal bool Replace { get; set; }
    internal bool Patch { get; set; }
    internal bool Delete { get; set; }
    internal bool Paused { get; set; }
}
