namespace Doka.Scim.Protocol.Accounts;

/// <summary>A versioned grant mapping approved for a particular source and group identity.</summary>
/// <param name="Source">The source of the group within its tenant.</param>
/// <param name="GroupId">The SCIM id of the group in that source.</param>
/// <param name="MappingId">The mapping that approved the grant.</param>
/// <param name="Right">The application right the group grants.</param>
/// <param name="IncludeIndirect">Whether a nested membership also grants the right.</param>
/// <param name="Tenant">The tenant of the group; null names the home tenant of the account policy.</param>
[PublicAPI]
public sealed record ScimGroupRight(
    string Source,
    string GroupId,
    string MappingId,
    string Right,
    bool IncludeIndirect = false,
    string? Tenant = null
);
