using System.Linq;

namespace Doka.Scim.Tests;

public sealed class ScimIdentitySchemaTests
{
    [Fact]
    public void UserSchema_Password_IsWriteOnlyAndNeverReturned()
    {
        // Act
        var found = ScimIdentitySchemas.User.TryGetAttribute("password", out var attribute);

        // Assert
        Assert.True(found);
        Assert.Equal(ScimMutability.WriteOnly, attribute?.Mutability);
        Assert.Equal(ScimReturned.Never, attribute?.Returned);
        Assert.True(attribute?.CaseExact);
        Assert.False(attribute?.Required);
    }

    [Theory]
    [InlineData("emails")]
    [InlineData("phoneNumbers")]
    [InlineData("ims")]
    [InlineData("photos")]
    [InlineData("entitlements")]
    [InlineData("roles")]
    [InlineData("x509Certificates")]
    public void UserSchema_EditableMultiValuedAttribute_HasWritableDisplay(
        string name
    )
    {
        // Act
        var found = ScimIdentitySchemas.User.TryGetAttribute(name, out var collection);
        ScimAttributeDefinition? display = null;
        var hasDisplay = collection?.TryGetSubAttribute("display", out display);

        // Assert
        Assert.True(found);
        Assert.True(collection?.MultiValued);
        Assert.True(hasDisplay);
        Assert.Equal(ScimMutability.ReadWrite, display?.Mutability);
    }

    [Fact]
    public void GroupSchema_Members_ReferenceDevicesAndKeepImmutableDisplay()
    {
        // Act
        var found = ScimIdentitySchemas.Group.TryGetAttribute("members", out var members);
        ScimAttributeDefinition? reference = null;
        ScimAttributeDefinition? display = null;
        var hasReference = members?.TryGetSubAttribute("$REF", out reference);
        var hasDisplay = members?.TryGetSubAttribute("display", out display);

        // Assert
        Assert.True(found);
        Assert.True(hasReference);
        Assert.Equal(["User", "Group", "Device", "EndpointApp"], reference?.ReferenceTypes);
        Assert.True(reference?.CaseExact);
        Assert.True(hasDisplay);
        Assert.Equal(ScimMutability.Immutable, display?.Mutability);
    }

    [Fact]
    public void StandardExtensions_AttributeNames_RedefineNoAttributeOfTheirBaseSchema()
    {
        // Arrange
        string[] common =
        [
            ScimAttributeNames.Schemas, ScimAttributeNames.Id, ScimAttributeNames.ExternalId, ScimAttributeNames.Meta,
        ];

        var extended = ScimResourceCatalog
            .Standard
            .ResourceTypes
            .SelectMany(type => type
                .Extensions
                .SelectMany(extension => extension.Schema.Attributes)
                .Select(attribute => (Type: type, Attribute: attribute)))
            .ToArray();

        // Act
        var redefined = extended
            .Where(entry => common.Contains(entry.Attribute.Name, StringComparer.OrdinalIgnoreCase)
                || entry.Type.BaseSchema.TryGetAttribute(entry.Attribute.Name, out _))
            .Select(entry => entry.Type.Name + ":" + entry.Attribute.Name)
            .ToArray();

        // Assert
        Assert.NotEmpty(extended);
        Assert.Empty(redefined);
    }
}
