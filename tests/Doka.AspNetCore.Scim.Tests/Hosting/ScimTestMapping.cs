namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Entry points a host can map below its SCIM route group.</summary>
internal enum ScimTestMapping
{
    Provider,
    Discovery,
    DiscoveryAndResources,
}
