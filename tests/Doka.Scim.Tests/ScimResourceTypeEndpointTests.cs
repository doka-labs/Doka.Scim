using System.Linq;

namespace Doka.Scim.Tests;

public sealed class ScimResourceTypeEndpointTests
{
    [Fact]
    public void StandardCatalog_EveryResourceType_UsesItsNameWithAnAppendedSAsEndpoint()
    {
        // Act
        var endpoints = ScimResourceCatalog
            .Standard
            .ResourceTypes
            .Select(type => (type.Name, type.Endpoint))
            .ToArray();

        // Assert
        Assert.Equal(
            [("User", "/Users"), ("Group", "/Groups"), ("Device", "/Devices"), ("EndpointApp", "/EndpointApps")],
            endpoints);
    }
}
