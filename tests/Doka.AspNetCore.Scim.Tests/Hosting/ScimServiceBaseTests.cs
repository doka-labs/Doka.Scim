namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimServiceBaseTests
{
    [Theory]
    [InlineData("https://scim.example/tenants/a/scim/v2?tenant=a")]
    [InlineData("https://scim.example/scim/v2?")]
    public void CreateProvisioningAccess_ServiceBaseWithQuery_ThrowsArgumentExceptionNamingServiceBase(
        string address
    )
    {
        // Arrange
        var scope = new ScimProvisioningScope("tenant", "source", "client");

        // Act
        var error = Record.Exception(() => new ScimProvisioningAccess(
            scope,
            new Uri(address),
            _ => true,
            (_, _) => true,
            (_, _) => true));

        // Assert
        Assert.Equal(
            "serviceBase",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData("https://scim.example/tenants/a/scim/v2?tenant=a")]
    [InlineData("https://scim.example/scim/v2?")]
    public void CreateDiscoveryAccess_ServiceBaseWithQuery_ThrowsArgumentExceptionNamingServiceBase(
        string address
    )
    {
        // Act
        var error = Record.Exception(() => new ScimDiscoveryAccess(
            "tenant",
            "source",
            new Uri(address),
            _ => true,
            (_, _) => true));

        // Assert
        Assert.Equal(
            "serviceBase",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData("https://scim.example/tenants/a/scim/v2")]
    [InlineData("https://scim.example/tenants/a/scim/v2/")]
    public void CreateAccess_ServiceBaseWithDeploymentPathAndNoQuery_KeepsThePathAsTheBase(
        string address
    )
    {
        // Arrange
        var serviceBase = new Uri(address);
        var scope = new ScimProvisioningScope("tenant", "source", "client");

        // Act
        var discovery = Record.Exception(() => new ScimDiscoveryAccess(
            "tenant",
            "source",
            serviceBase,
            _ => true,
            (_, _) => true));

        var provisioning = new ScimProvisioningAccess(scope, serviceBase, _ => true, (_, _) => true, (_, _) => true);

        // Assert
        Assert.Null(discovery);
        Assert.Equal(new Uri("https://scim.example/tenants/a/scim/v2/"), provisioning.Scope.ServiceBase);
    }

    // RFC 9110 section 4.2.4: a sender must not put the user information of an http URI into a message.
    [Theory]
    [InlineData("https://user@scim.example/scim/v2")]
    [InlineData("https://user:word@scim.example/scim/v2")]
    [InlineData("https://@scim.example/scim/v2")]
    public void CreateProvisioningAccess_ServiceBaseWithUserInformation_ThrowsArgumentExceptionNamingServiceBase(
        string address
    )
    {
        // Arrange
        var scope = new ScimProvisioningScope("tenant", "source", "client");

        // Act
        var error = Record.Exception(() => new ScimProvisioningAccess(
            scope,
            new Uri(address),
            _ => true,
            (_, _) => true,
            (_, _) => true));

        // Assert
        Assert.Equal(
            "serviceBase",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void CreateDiscoveryAccess_ServiceBaseWithUserInformation_ThrowsArgumentExceptionNamingServiceBase()
    {
        // Arrange
        var address = new Uri("https://user@scim.example/scim/v2");

        // Act
        var error = Record.Exception(() => new ScimDiscoveryAccess(
            "tenant",
            "source",
            address,
            _ => true,
            (_, _) => true));

        // Assert
        Assert.Equal(
            "serviceBase",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }
}
