namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeliveryStreamRecord.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeliveryStreamRecord : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimDeliveryStreamRecord(
        string id
    )
    {
        Id = id;
    }

    internal string Id { get; init; }
    internal long LastSequence { get; set; }
    internal long ConfirmedSequence { get; set; }
    internal long ConfirmedRevision { get; set; }
    internal bool Tombstoned { get; set; }
    internal string? RecoveryId { get; set; }
}
