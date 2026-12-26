using System.Linq;

namespace Doka.Scim.Tests;

public sealed class ScimResourceCatalogTests
{
    [Theory]
    [InlineData("https://example.test/Staff%20%C3%84?view=one#active")]
    [InlineData("/Staff%20%C3%84")]
    public void TryParse_WellFormedEscapedReference_KeepsOriginalText(
        string input
    )
    {
        // Act
        var parsed = ScimReferenceUri.TryParse(input, out var reference);

        // Assert
        Assert.True(parsed);
        Assert.Equal(input, reference?.OriginalString);
    }

    [Theory]
    [InlineData("https://example.test/Staff%20%C3%84%XZ")]
    [InlineData("https://example.test/Staff %20%C3%84")]
    [InlineData("https://bad host/Staff%20%C3%84")]
    [InlineData("https://example.test/Staff%20%C3%84?q=%XZ")]
    [InlineData("https://example.test/Staff/\u00c4")]
    [InlineData("https://ex\u00e4mple.test/Staff")]
    [InlineData("Staff/\u00c4")]
    [InlineData("urn:example:\u00c4")]
    public void TryParse_MalformedEscapedReference_ReturnsFalse(
        string input
    )
    {
        // Act
        var parsed = ScimReferenceUri.TryParse(input, out _);

        // Assert
        Assert.False(parsed);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("has-bulkId-key")]
    [InlineData("id\nkey")]
    public void CatalogConstructor_UnaddressableDiscoveryIdWithValidName_ThrowsArgumentException(
        string id
    )
    {
        // Arrange
        var type = new ScimResourceTypeDefinition("Site", "/Sites", ScimIdentitySchemas.Group) { Id = id };

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([type]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void CatalogConstructor_EndpointWithLiteralPercentZeroZero_RegistersResourceType()
    {
        // Arrange
        var literal = new ScimResourceTypeDefinition("Site", "/Sites%2500", ScimIdentitySchemas.Group);

        // Act
        var catalog = new ScimResourceCatalog([literal]);

        // Assert
        Assert.Same(literal, Assert.Single(catalog.ResourceTypes));
    }

    [Fact]
    public void CatalogConstructor_EndpointWithEncodedNul_ThrowsArgumentException()
    {
        // Arrange
        var nul = new ScimResourceTypeDefinition("Site", "/Sites%00", ScimIdentitySchemas.Group);

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([nul]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void CatalogConstructor_DiscoveryIdsDifferingOnlyInCase_RegistersBothResourceTypes()
    {
        // Arrange
        var first = new ScimResourceTypeDefinition("Site", "/Sites", ScimIdentitySchemas.Group) { Id = "entry" };
        var distinct = new ScimResourceTypeDefinition("..", "/Desks", ScimIdentitySchemas.Group) { Id = "Entry" };

        // Act
        var catalog = new ScimResourceCatalog([first, distinct]);

        // Assert
        Assert.Equal(2, catalog.ResourceTypes.Length);
    }

    [Fact]
    public void CatalogConstructor_SameDiscoveryIdOnTwoResourceTypes_ThrowsArgumentException()
    {
        // Arrange
        var first = new ScimResourceTypeDefinition("Site", "/Sites", ScimIdentitySchemas.Group) { Id = "entry" };
        var duplicate = new ScimResourceTypeDefinition("Floor", "/Floors", ScimIdentitySchemas.Group) { Id = "entry" };

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([first, duplicate]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void CatalogConstructor_NamesDifferingOnlyInCaseWithDefaultIds_KeepsBothNamesAndIds()
    {
        // Arrange
        var upper = UpperBadge(false);
        var lower = new ScimResourceTypeDefinition("badge", "/Requested", ScimIdentitySchemas.User);

        // Act
        var catalog = new ScimResourceCatalog([upper, lower]);

        // Assert
        Assert.Equal(["Badge", "badge"], catalog.ResourceTypes.Select(type => type.Name));
        Assert.Equal(["Badge", "badge"], catalog.ResourceTypes.Select(type => type.Id));
    }

    [Fact]
    public void CatalogConstructor_NamesDifferingOnlyInCaseWithExplicitIds_KeepsBothNamesAndIds()
    {
        // Arrange
        var upper = UpperBadge(true);
        var lower = new ScimResourceTypeDefinition("badge", "/Requested", ScimIdentitySchemas.User) { Id = "entry" };

        // Act
        var catalog = new ScimResourceCatalog([upper, lower]);

        // Assert
        Assert.Equal(["Badge", "badge"], catalog.ResourceTypes.Select(type => type.Name));
        Assert.Equal(["Entry", "entry"], catalog.ResourceTypes.Select(type => type.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CatalogConstructor_SameResourceNameOnTwoResourceTypes_ThrowsArgumentException(
        bool explicitIds
    )
    {
        // Arrange
        var upper = UpperBadge(explicitIds);
        var duplicateName =
            new ScimResourceTypeDefinition("Badge", "/Other", ScimIdentitySchemas.User) { Id = "other" };

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([upper, duplicateName]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CatalogConstructor_DiscoveryIdOfAnotherResourceName_ThrowsArgumentException(
        bool explicitIds
    )
    {
        // Arrange
        var upper = UpperBadge(explicitIds);
        var duplicateId = new ScimResourceTypeDefinition("Other", "/Other", ScimIdentitySchemas.User) { Id = upper.Id };

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([upper, duplicateId]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CatalogConstructor_EndpointDifferingOnlyInCase_ThrowsArgumentException(
        bool explicitIds
    )
    {
        // Arrange
        var upper = UpperBadge(explicitIds);
        var routeCollision = new ScimResourceTypeDefinition("badge", "/issued", ScimIdentitySchemas.User);

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([upper, routeCollision]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [MemberData(nameof(DeviceExtensionIds))]
    public void ResourceTypeConstructor_DeviceExtensionOnDeviceResource_KeepsRegisteredSchema(
        string schemaId
    )
    {
        // Arrange
        var schema = ScimDeviceSchemas.DeviceExtensions.Single(extension => extension.Id == schemaId);

        // Act
        var device = new ScimResourceTypeDefinition(
            "Sensor",
            "/Sensors",
            ScimDeviceSchemas.Device,
            [new ScimSchemaExtension(schema, false)]);

        // Assert
        Assert.Same(
            schema,
            Assert.Single(device.Extensions)
                .Schema);
    }

    [Theory]
    [MemberData(nameof(DeviceExtensionIds))]
    public void ResourceTypeConstructor_DeviceExtensionIdRedeclaredOnOtherResource_ThrowsArgumentException(
        string schemaId
    )
    {
        // Arrange
        var copy = new ScimSchemaDefinition(schemaId.ToUpperInvariant(), "Alias", []);

        // Act
        var error = Record.Exception(() => new ScimResourceTypeDefinition(
            "Account",
            "/Accounts",
            ScimIdentitySchemas.User,
            [new ScimSchemaExtension(copy, false)]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [MemberData(nameof(DeviceExtensionIds))]
    public void ResourceTypeConstructor_DeviceExtensionAsBaseSchema_ThrowsArgumentException(
        string schemaId
    )
    {
        // Arrange
        var schema = ScimDeviceSchemas.DeviceExtensions.Single(extension => extension.Id == schemaId);

        // Act
        var error = Record.Exception(() => new ScimResourceTypeDefinition("Sensor", "/Sensors", schema));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [MemberData(nameof(BlePairingMethodIds))]
    public void ResourceTypeConstructor_BlePairingMethodAsDeviceExtension_ThrowsArgumentException(
        string schemaId
    )
    {
        // Arrange
        var method = ScimDeviceSchemas.BlePairingMethods.Single(pairing => pairing.Id == schemaId);

        // Act
        var error = Record.Exception(() => new ScimResourceTypeDefinition(
            "Sensor",
            "/Sensors",
            ScimDeviceSchemas.Device,
            [new ScimSchemaExtension(method, false)]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [MemberData(nameof(BlePairingMethodIds))]
    public void ResourceTypeConstructor_BlePairingMethodAsBaseSchema_ThrowsArgumentException(
        string schemaId
    )
    {
        // Arrange
        var method = ScimDeviceSchemas.BlePairingMethods.Single(pairing => pairing.Id == schemaId);

        // Act
        var error = Record.Exception(() => new ScimResourceTypeDefinition("Method", "/Methods", method));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void CatalogConstructor_ExtensionSharedByTwoResourceTypes_RegistersOneDescriptor()
    {
        // Arrange
        var extension = MetadataExtension();
        var first = MetadataResource("A", ScimIdentitySchemas.User, extension, required: false);
        var second = MetadataResource("B", ScimIdentitySchemas.Group, extension, required: true);

        // Act
        var catalog = new ScimResourceCatalog([first, second]);

        // Assert
        Assert.Same(extension, Assert.Single(catalog.Schemas.Schemas, schema => schema.Id == extension.Id));
    }

    [Fact]
    public void CatalogConstructor_SchemaIdWithConflictingDefinition_ThrowsArgumentException()
    {
        // Arrange
        var extension = MetadataExtension();
        var first = MetadataResource("A", ScimIdentitySchemas.User, extension, required: false);
        var incompatible = new ScimResourceTypeDefinition(
            "C",
            "/C",
            new ScimSchemaDefinition(
                extension.Id,
                "ConflictingSchema",
                [new ScimAttributeDefinition("label", ScimAttributeType.Boolean)]));

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([first, incompatible]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void ResourceTypeConstructor_LegacyBaseSchema_UsesItsResourceBaseForm()
    {
        // Arrange
        var legacy = LegacySchema();
        var extension = LocalExtension();

        // Act
        var type = new ScimResourceTypeDefinition(
            "Legacy",
            "/Legacy",
            legacy,
            [new ScimSchemaExtension(extension, false)]);

        // Assert
        Assert.Same(type.BaseSchema, legacy.AsResourceBase());
    }

    [Fact]
    public void TryResolveAttribute_IdOfLegacyBaseSchema_HasRfcCharacteristics()
    {
        // Arrange
        var catalog = LegacyCatalog(out var legacy, out _);

        // Act
        var resolved = catalog.Schemas.TryResolveAttribute(legacy.Id, "id", null, out var id);

        // Assert
        Assert.True(resolved);
        Assert.Equal(ScimAttributeType.Text, id?.Type);
        Assert.Equal(ScimMutability.ReadOnly, id?.Mutability);
        Assert.True(id?.CaseExact);
    }

    [Fact]
    public void TryResolveAttribute_ExternalIdOfLegacyBaseSchema_HasRfcCharacteristics()
    {
        // Arrange
        var catalog = LegacyCatalog(out var legacy, out _);

        // Act
        var resolved = catalog.Schemas.TryResolveAttribute(legacy.Id, "externalId", null, out var external);

        // Assert
        Assert.True(resolved);
        Assert.False(external?.Required);
        Assert.Equal(ScimUniqueness.None, external?.Uniqueness);
    }

    [Fact]
    public void TryResolveAttribute_ExtensionAttributeNamedLikeCommonAttribute_KeepsLocalDefinition()
    {
        // Arrange
        var catalog = LegacyCatalog(out _, out var extension);

        // Act
        var resolved = catalog.Schemas.TryResolveAttribute(extension.Id, "id", null, out var local);

        // Assert
        Assert.True(resolved);
        Assert.Equal(ScimAttributeType.Boolean, local?.Type);
    }

    [Theory]
    [InlineData("User", "/Members")]
    [InlineData("Another", "/users")]
    [InlineData("Another", "/Users/.search")]
    [InlineData("Another", "/AsyncResults")]
    [InlineData("Another", "/Schemas")]
    public void CatalogConstructor_ResourceConflictingWithMountedRoute_ThrowsArgumentException(
        string name,
        string endpoint
    )
    {
        // Arrange
        var resource = new ScimResourceTypeDefinition(name, endpoint, ScimIdentitySchemas.Group);

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([ScimIdentityResourceTypes.User, resource]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    public static TheoryData<string> DeviceExtensionIds()

        // WHY: The theory rows keep their explicit projection instead of a spread.
        // ReSharper disable once UseCollectionExpression
        => new(ScimDeviceSchemas.DeviceExtensions.Select(schema => schema.Id));

    public static TheoryData<string> BlePairingMethodIds()

        // WHY: The theory rows keep their explicit projection instead of a spread.
        // ReSharper disable once UseCollectionExpression
        => new(ScimDeviceSchemas.BlePairingMethods.Select(schema => schema.Id));

    private static ScimResourceTypeDefinition UpperBadge(
        bool explicitIds
    ) => new("Badge", "/Issued", ScimIdentitySchemas.User)
    {
        Id = explicitIds
            ? "Entry"
            : "Badge",
    };

    private static ScimSchemaDefinition MetadataExtension() => new(
        "urn:example:metadata",
        "Metadata",
        [new ScimAttributeDefinition("label", ScimAttributeType.Text)]);

    private static ScimResourceTypeDefinition MetadataResource(
        string name,
        ScimSchemaDefinition baseSchema,
        ScimSchemaDefinition extension,
        bool required
    ) => new(name, "/" + name, baseSchema, [new ScimSchemaExtension(extension, required)]);

    private static ScimSchemaDefinition LegacySchema() => new(
        "urn:example:legacy",
        "Legacy",
        [
            new ScimAttributeDefinition("id", ScimAttributeType.Boolean),
            new ScimAttributeDefinition(
                "externalId",
                ScimAttributeType.Text,
                required: true,
                uniqueness: ScimUniqueness.Global),
        ]);

    private static ScimSchemaDefinition LocalExtension() => new(
        "urn:example:local",
        "Local",
        [new ScimAttributeDefinition("id", ScimAttributeType.Boolean)]);

    private static ScimResourceCatalog LegacyCatalog(
        out ScimSchemaDefinition legacy,
        out ScimSchemaDefinition extension
    )
    {
        legacy = LegacySchema();
        extension = LocalExtension();
        var type = new ScimResourceTypeDefinition(
            "Legacy",
            "/Legacy",
            legacy,
            [new ScimSchemaExtension(extension, false)]);

        return new ScimResourceCatalog([type]);
    }
}
