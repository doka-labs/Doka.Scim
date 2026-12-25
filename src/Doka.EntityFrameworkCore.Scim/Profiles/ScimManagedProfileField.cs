namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for a managed application profile field in host-generated EF models.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimManagedProfileField : IScimAccountState, IScimStorageMetadata
{
    internal ScimManagedProfileField(
        string id,
        string accountId,
        string destination,
        string mappingId
    )
    {
        Id = id;
        AccountId = accountId;
        Destination = destination;
        MappingId = mappingId;
    }

    internal string Id { get; init; }
    internal string AccountId { get; init; }
    internal string Destination { get; init; }
    internal string MappingId { get; set; }
    internal long Generation { get; set; }
    internal string PolicyFingerprint { get; set; } = string.Empty;
    internal long Revision { get; set; }
    internal bool Managed { get; set; }
    internal bool ClearOnRelease { get; set; }
    internal string? DesiredJson { get; set; }
    internal string? OverrideJson { get; set; }
    internal string OriginsJson { get; set; } = "[]";
    internal long? ReleasedUtcTicks { get; set; }
}
