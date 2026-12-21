using System.Linq;
using Doka.Scim.Discovery;

namespace Doka.Scim.Tests.Discovery;

public sealed partial class ScimDiscoverySchemasTests
{
    [Theory]
    [InlineData("type", true)]
    [InlineData("name", true)]
    [InlineData("description", true)]
    [InlineData("specUri", false)]
    [InlineData("documentationUri", false)]
    [InlineData("primary", false)]
    public void ServiceProviderConfig_AuthenticationSchemeMember_HasItsRequiredFlag(
        string name,
        bool required
    )
    {
        // Act
        var schemes = Field(ScimDiscoverySchemas.ServiceProviderConfig, "authenticationSchemes");
        var member = Member(schemes, name);

        // Assert
        Assert.True(schemes.Required);
        Assert.Equal(required, member.Required);
        Assert.Equal(ScimMutability.ReadOnly, member.Mutability);
    }

    [Fact]
    public void ServiceProviderConfig_AuthenticationSchemeType_SuggestsEveryRegisteredScheme()
    {
        // Act
        var type = Member(Field(ScimDiscoverySchemas.ServiceProviderConfig, "authenticationSchemes"), "type");

        // Assert
        Assert.Equal(
            ["oauth", "oauth2", "oauthbearertoken", "httpbasic", "httpdigest"],
            type
                .CanonicalValues
                .AsSpan()
                .ToArray());
    }

    [Theory]
    [InlineData("bulk", "maxOperations")]
    [InlineData("bulk", "maxPayloadSize")]
    [InlineData("filter", "maxResults")]
    public void ServiceProviderConfig_Limit_IsARequiredReadOnlyInteger(
        string capability,
        string name
    )
    {
        // Act
        var limit = Member(Field(ScimDiscoverySchemas.ServiceProviderConfig, capability), name);

        // Assert
        Assert.True(limit.Required);
        Assert.Equal(ScimAttributeType.WholeNumber, limit.Type);
        Assert.Equal(ScimMutability.ReadOnly, limit.Mutability);
    }

    [Theory]
    [InlineData("id", false)]
    [InlineData("name", true)]
    [InlineData("description", false)]
    [InlineData("endpoint", true)]
    [InlineData("schema", true)]
    [InlineData("schemaExtensions", false)]
    public void ResourceType_Attribute_IsReadOnlyWithItsRequiredFlag(
        string name,
        bool required
    )
    {
        // Act
        var field = Field(ScimDiscoverySchemas.ResourceType, name);

        // Assert
        Assert.Equal(required, field.Required);
        Assert.Equal(ScimMutability.ReadOnly, field.Mutability);
    }

    [Fact]
    public void ServiceProviderConfig_EveryAttribute_IsReadOnly()
    {
        // Arrange
        var fields = ScimDiscoverySchemas
            .ServiceProviderConfig
            .Attributes
            .SelectMany(field => field.SubAttributes.Prepend(field))
            .ToArray();

        // Act
        var writable = fields
            .Where(field => field.Mutability != ScimMutability.ReadOnly)
            .Select(field => field.Name)
            .ToArray();

        // Assert
        Assert.NotEmpty(fields);
        Assert.Empty(writable);
    }
}
