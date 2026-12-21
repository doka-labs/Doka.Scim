namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeviceGrantChange.</summary>
[PublicAPI]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeviceGrantChange : IScimStorageMetadata
{
    internal ScimDeviceGrantChange(
        string actorKey,
        string resourceKey,
        string administratorKey,
        string generation,
        string reason
    )
    {
        ActorKey = actorKey;
        ResourceKey = resourceKey;
        AdministratorKey = administratorKey;
        Generation = generation;
        Reason = reason;
    }

    internal string ActorKey { get; init; }
    internal long Revision { get; init; }
    internal string ResourceKey { get; init; }
    internal string AdministratorKey { get; init; }
    internal string Generation { get; init; }
    internal string Reason { get; init; }
    internal ScimDeviceDelegatedOperations Operations { get; init; }
    internal bool Paused { get; init; }
    internal long UtcTicks { get; init; }
}
