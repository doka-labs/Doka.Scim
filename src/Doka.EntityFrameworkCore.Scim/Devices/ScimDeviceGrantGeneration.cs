namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeviceGrantGeneration.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeviceGrantGeneration : IScimStorageMetadata
{
    internal ScimDeviceGrantGeneration(
        string actorKey
    )
    {
        ActorKey = actorKey;
    }

    internal string ActorKey { get; init; }
    internal long Revision { get; set; }
}
