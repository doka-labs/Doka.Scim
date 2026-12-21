namespace Doka.Scim.Protocol.Credentials;

/// <summary>Trusted identity of one operational search-index key and its protection context.</summary>
/// <param name="Installation">Stable provider installation identity.</param>
/// <param name="Tenant">Stable tenant identity.</param>
/// <param name="Source">Stable provisioning inventory source.</param>
/// <param name="Index">Stable index identity in this inventory.</param>
/// <param name="ConstructionVersion">Version of the index construction that consumes the key.</param>
/// <param name="KeyPurpose">Role assigned to this operational key.</param>
/// <param name="KeyId">Immutable identity of this version of the operational key.</param>
[PublicAPI]
public sealed record ScimIndexKeyBinding(
    string Installation,
    string Tenant,
    string Source,
    string Index,
    string ConstructionVersion,
    string KeyPurpose,
    string KeyId
);
