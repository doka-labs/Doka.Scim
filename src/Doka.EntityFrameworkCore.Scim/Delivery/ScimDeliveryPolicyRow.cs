namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeliveryPolicyRow.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeliveryPolicyRow : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimDeliveryPolicyRow(
        string id,
        string revision,
        long generation,
        string fingerprint,
        string changedBy
    )
    {
        Id = id;
        Revision = revision;
        Generation = generation;
        Fingerprint = fingerprint;
        ChangedBy = changedBy;
    }

    internal string Id { get; init; }
    internal string Revision { get; set; }
    internal long Generation { get; set; }
    internal string Fingerprint { get; set; }
    internal string ChangedBy { get; set; }
    internal long ChangedAt { get; set; }
}
