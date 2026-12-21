namespace Doka.Scim.Protocol.Discovery;

/// <summary>Identifies the discovery grant requested from the trusted host.</summary>
[PublicAPI]
public enum ScimDiscoveryEndpoint
{
    /// <summary>The schema descriptions.</summary>
    Schemas,

    /// <summary>The endpoints and their base and extension schemas.</summary>
    ResourceTypes,

    /// <summary>The public or protected service capability description.</summary>
    ServiceProviderConfig,
}
