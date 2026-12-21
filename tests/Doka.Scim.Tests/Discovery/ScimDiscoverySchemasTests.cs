using System.Linq;
using Doka.Scim.Discovery;

namespace Doka.Scim.Tests.Discovery;

public sealed partial class ScimDiscoverySchemasTests
{
    [Theory]
    [InlineData("patch")]
    [InlineData("bulk")]
    [InlineData("filter")]
    [InlineData("changePassword")]
    [InlineData("sort")]
    [InlineData("etag")]
    public void ServiceProviderConfig_MandatoryCapability_HasRequiredReadOnlySupportedFlag(
        string name
    )
    {
        // Act
        var capability = Field(ScimDiscoverySchemas.ServiceProviderConfig, name);
        var supported = Member(capability, "supported");

        // Assert
        Assert.True(capability.Required);
        Assert.False(capability.MultiValued);
        Assert.True(supported.Required);
        Assert.Equal(ScimAttributeType.Boolean, supported.Type);
        Assert.Equal(ScimMutability.ReadOnly, supported.Mutability);
    }

    [Fact]
    public void ServiceProviderConfig_Pagination_IsOptionalWithRequiredMethodFlags()
    {
        // Act
        var pagination = Field(ScimDiscoverySchemas.ServiceProviderConfig, "pagination");

        // Assert
        Assert.False(pagination.Required);
        Assert.True(
            Member(pagination, "cursor")
                .Required);

        Assert.True(
            Member(pagination, "index")
                .Required);

        Assert.Equal(
            ["cursor", "index"],
            Member(pagination, "defaultPaginationMethod")
                .CanonicalValues
                .AsSpan()
                .ToArray());
    }

    [Theory]
    [InlineData("defaultPageSize")]
    [InlineData("maxPageSize")]
    [InlineData("cursorTimeout")]
    public void ServiceProviderConfig_PaginationLimit_IsOptionalWholeNumber(
        string name
    )
    {
        // Act
        var limit = Member(Field(ScimDiscoverySchemas.ServiceProviderConfig, "pagination"), name);

        // Assert
        Assert.False(limit.Required);
        Assert.Equal(ScimAttributeType.WholeNumber, limit.Type);
    }

    [Fact]
    public void ServiceProviderConfig_SecurityEvents_IsOptionalWithTypedMembers()
    {
        // Act
        var events = Field(ScimDiscoverySchemas.ServiceProviderConfig, "securityEvents");
        var mode = Member(events, "asyncRequest");
        var eventUris = Member(events, "eventUris");

        // Assert
        Assert.False(events.Required);
        Assert.False(mode.CaseExact);
        Assert.Equal(
            ["none", "long", "request"],
            mode
                .CanonicalValues
                .AsSpan()
                .ToArray());

        Assert.True(eventUris.MultiValued);
        Assert.Equal(ScimAttributeType.Text, eventUris.Type);
    }

    [Fact]
    public void ResourceType_SchemaExtensions_IsOptionalListWhoseEntriesRequireBothMembers()
    {
        // Act
        var extensions = Field(ScimDiscoverySchemas.ResourceType, "schemaExtensions");
        var required = Member(extensions, "required");
        var schema = Member(extensions, "schema");

        // Assert
        Assert.False(extensions.Required);
        Assert.True(extensions.MultiValued);
        Assert.Equal(ScimMutability.ReadOnly, extensions.Mutability);
        Assert.Equal(ScimReturned.Default, extensions.Returned);
        Assert.True(required.Required);
        Assert.Equal(ScimAttributeType.Boolean, required.Type);
        Assert.True(schema.Required);
        Assert.True(schema.CaseExact);
        Assert.Equal(
            ["uri"],
            schema
                .ReferenceTypes
                .AsSpan()
                .ToArray());
    }

    [Fact]
    public void ResourceType_Name_IsCaseExactAndServerUnique()
    {
        // Act
        var key = Field(ScimDiscoverySchemas.ResourceType, "name");

        // Assert
        Assert.True(key.CaseExact);
        Assert.Equal(ScimUniqueness.Server, key.Uniqueness);
    }

    [Fact]
    public void ResourceType_Endpoint_IsCaseExactAndUniqueWithinTheServer()
    {
        // Act
        var endpoint = Field(ScimDiscoverySchemas.ResourceType, "endpoint");

        // Assert
        Assert.True(endpoint.CaseExact);
        Assert.Equal(ScimUniqueness.Server, endpoint.Uniqueness);
    }

    [Fact]
    public void ServiceProviderConfig_Id_IsNotDeclared()
    {
        // Act
        var declared = ScimDiscoverySchemas.ServiceProviderConfig.TryGetAttribute("id", out _);

        // Assert
        Assert.False(declared);
    }

    [Fact]
    public void ResourceType_Id_IsOptionalAndReturnedByDefault()
    {
        // Act
        var typeId = Field(ScimDiscoverySchemas.ResourceType, "id");

        // Assert
        Assert.False(typeId.Required);
        Assert.Equal(ScimReturned.Default, typeId.Returned);
    }

    [Fact]
    public void Schema_EveryAttribute_IsReadOnlyAndOnlyIdIsAlwaysReturned()
    {
        // Act
        var fields = ScimDiscoverySchemas.Schema.Attributes;

        // Assert
        Assert.All(fields, field => Assert.Equal(ScimMutability.ReadOnly, field.Mutability));
        Assert.Equal(
            ["id"],
            fields
                .Where(field => field.Returned == ScimReturned.Always)
                .Select(field => field.Name)
                .ToArray());

        Assert.Equal(
            ["id"],
            fields
                .Where(field => field.Returned != ScimReturned.Default)
                .Select(field => field.Name)
                .ToArray());
    }

    [Fact]
    public void Schema_TopLevelAttributes_KeepNameAndDescriptionOptionalAndIdAlwaysReturned()
    {
        // Act
        var schema = ScimDiscoverySchemas.Schema;

        // Assert
        Assert.False(
            Field(schema, "name")
                .Required);

        Assert.False(
            Field(schema, "description")
                .Required);

        Assert.Equal(
            ScimReturned.Always,
            Field(schema, "id")
                .Returned);
    }

    [Fact]
    public void Schema_SubAttributes_IsOptionalAndMultiValued()
    {
        // Act
        var subAttributes = Member(Field(ScimDiscoverySchemas.Schema, "attributes"), "subAttributes");

        // Assert
        Assert.False(subAttributes.Required);
        Assert.True(subAttributes.MultiValued);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Schema_AttributeDescriptor_DescribesBinaryAndReferenceCharacteristics(
        bool nested
    )
    {
        // Act
        var attributes = Field(ScimDiscoverySchemas.Schema, "attributes");
        var descriptor = nested
            ? Member(attributes, "subAttributes")
            : attributes;

        // Assert
        Assert.Contains(
            "binary",
            Member(descriptor, "type")
                .CanonicalValues);

        Assert.True(
            Member(descriptor, "referenceTypes")
                .MultiValued);

        Assert.True(
            Member(descriptor, "required")
                .Required);

        Assert.True(
            Member(descriptor, "returned")
                .Required);

        Assert.True(
            Member(descriptor, "mutability")
                .Required);

        Assert.False(
            Member(descriptor, "canonicalValues")
                .Required);
    }

    [Fact]
    public void ServiceProviderConfig_AuthenticationSchemes_DistinguishMethodTypeFromHumanReadableName()
    {
        // Act
        var schemes = Field(ScimDiscoverySchemas.ServiceProviderConfig, "authenticationSchemes");
        var type = Member(schemes, "type");
        var primary = Member(schemes, "primary");

        // Assert
        Assert.True(schemes.MultiValued);
        Assert.True(type.Required);
        Assert.Contains("oauthbearertoken", type.CanonicalValues);
        Assert.True(
            Member(schemes, "name")
                .Required);

        Assert.Equal(ScimAttributeType.Boolean, primary.Type);
        Assert.False(primary.Required);
    }

    [Theory]
    [InlineData(null, "documentationUri")]
    [InlineData("authenticationSchemes", "specUri")]
    [InlineData("authenticationSchemes", "documentationUri")]
    public void ServiceProviderConfig_DocumentationLink_IsCaseExactExternalReference(
        string? parent,
        string name
    )
    {
        // Act
        var config = ScimDiscoverySchemas.ServiceProviderConfig;
        var link = parent is null
            ? Field(config, name)
            : Member(Field(config, parent), name);

        // Assert
        Assert.True(link.CaseExact);
        Assert.Equal(
            ["external"],
            link
                .ReferenceTypes
                .AsSpan()
                .ToArray());
    }

    [Fact]
    public void TryResolveAttribute_SubAttributeInItsOwnDiscoveryResource_ReturnsItsDefinition()
    {
        // Arrange
        var schemas = DiscoveryRegistry();

        // Act
        var resolved = schemas.TryResolveAttribute(
            ScimDiscoverySchemas.ServiceProviderConfig.Id,
            "BULK",
            "maxPayloadSize",
            out var size);

        // Assert
        Assert.True(resolved);
        Assert.Equal(ScimAttributeType.WholeNumber, size?.Type);
    }

    [Fact]
    public void TryResolveAttribute_SubAttributeOfOtherDiscoveryResource_ReturnsFalse()
    {
        // Arrange
        var schemas = DiscoveryRegistry();

        // Act
        var resolved = schemas.TryResolveAttribute(
            ScimDiscoverySchemas.ResourceType.Id,
            "BULK",
            "maxPayloadSize",
            out _);

        // Assert
        Assert.False(resolved);
    }

    private static ScimSchemaRegistry DiscoveryRegistry() => new(
    [
        ScimDiscoverySchemas.ServiceProviderConfig, ScimDiscoverySchemas.ResourceType, ScimDiscoverySchemas.Schema,
    ]);

    private static ScimAttributeDefinition Field(
        ScimSchemaDefinition schema,
        string name
    ) => schema.Attributes.Single(field => field.Name == name);

    private static ScimAttributeDefinition Member(
        ScimAttributeDefinition parent,
        string name
    ) => parent.SubAttributes.Single(member => member.Name == name);
}
