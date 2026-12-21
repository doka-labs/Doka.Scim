namespace Doka.Scim.Protocol.Discovery;

/// <summary>Public description of an authentication mechanism accepted by the host.</summary>
[PublicAPI]
public sealed record ScimAuthenticationScheme(
    string Type,
    string Name,
    string Description,
    Uri? Specification = null,
    Uri? Documentation = null,
    bool Primary = false
);
