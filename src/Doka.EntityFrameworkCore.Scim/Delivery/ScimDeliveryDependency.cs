namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeliveryDependency.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeliveryDependency : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimDeliveryDependency(
        string id,
        string message,
        string requires,
        long minimumRevision,
        bool requireLive
    )
    {
        Id = id;
        Message = message;
        Requires = requires;
        MinimumRevision = minimumRevision;
        RequireLive = requireLive;
    }

    internal string Id { get; init; }
    internal string Message { get; init; }
    internal string Requires { get; init; }
    internal long MinimumRevision { get; init; }
    internal bool RequireLive { get; init; }
}
