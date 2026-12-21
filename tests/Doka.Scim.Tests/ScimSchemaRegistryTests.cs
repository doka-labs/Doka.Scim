using System.Collections.Generic;
using System.Text.Json;
using Doka.Scim.Discovery;

namespace Doka.Scim.Tests;

public sealed partial class ScimSchemaRegistryTests
{
    private const string SchemaId = "urn:example:custom:people";

    [Fact]
    public void TryResolveAttribute_QualifiedSubAttributeInOtherCase_ReturnsDeclaredReference()
    {
        // Arrange
        var registry = MemberRegistry(out var member, out var reference);

        // Act
        var resolved = registry.TryResolveAttribute(SchemaId.ToUpperInvariant(), "MEMBERS", "$ref", out var attribute);

        // Assert
        Assert.True(resolved);
        Assert.Same(reference, attribute);
        Assert.Equal("$ref", attribute?.Name);
        Assert.Equal("Group", Assert.Single(attribute?.ReferenceTypes ?? []));
        Assert.True(member.MultiValued);
    }

    [Theory]
    [InlineData(SchemaId, "$ref", null)]
    [InlineData("urn:example:other", "members", "$ref")]
    [InlineData(SchemaId, "members", "missing")]
    public void TryResolveAttribute_PathOutsideDeclaredScope_ReturnsFalse(
        string schemaId,
        string name,
        string? subAttribute
    )
    {
        // Arrange
        var registry = MemberRegistry(out _, out _);

        // Act
        var resolved = registry.TryResolveAttribute(schemaId, name, subAttribute, out _);

        // Assert
        Assert.False(resolved);
    }

    [Theory]
    [MemberData(nameof(UndeclaredReferenceTargets))]
    public void SchemaConstructor_ReferenceWithoutDeclaredTarget_ThrowsArgumentException(
        bool nested,
        string[]? targets
    )
    {
        // Act
        var error = Record.Exception(() =>
        {
            var field = new ScimAttributeDefinition("target", ScimAttributeType.Reference, referenceTypes: targets);
            var root = nested
                ? new ScimAttributeDefinition("links", ScimAttributeType.Complex, subAttributes: [field])
                : field;

            _ = new ScimSchemaDefinition(SchemaId, null, [root]);
        });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Accepts_ReferenceWithoutDeclaredTarget_ReturnsFalse()
    {
        // Arrange
        var unresolved = new ScimAttributeDefinition("target", ScimAttributeType.Reference);

        // Act
        var accepted = ScimReferenceUri.Accepts(unresolved, "urn:example:identifier");

        // Assert
        Assert.False(accepted);
    }

    [Fact]
    public void CatalogConstructor_EndpointEquivalentAfterUnescaping_ThrowsArgumentException()
    {
        // Arrange
        var users = ScimIdentityResourceTypes.User;
        var alias = new ScimResourceTypeDefinition("Alternate", "/%55sers", users.BaseSchema);

        // Act
        var error = Record.Exception(() => new ScimResourceCatalog([users, alias]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void StandardCatalog_AttributeAtAnyDepth_DeclaresTargetsExactlyWhenItIsAReference()
    {
        // Act
        List<ScimAttributeDefinition> fields = [];
        foreach (var schema in ScimResourceCatalog.Standard.Schemas.Schemas)
        {
            var pending = new Stack<ScimAttributeDefinition>(schema.Attributes);
            while (pending.TryPop(out var field))
            {
                fields.Add(field);
                foreach (var child in field.SubAttributes)
                {
                    pending.Push(child);
                }
            }
        }

        // Assert
        Assert.All(
            fields,
            field => Assert.Equal(field.Type == ScimAttributeType.Reference, !field.ReferenceTypes.IsEmpty));
    }

    [Fact]
    public void DiscoverySchema_ReferenceTypesCharacteristic_IsOptionalAndMultiValued()
    {
        // Act
        var found = ScimDiscoverySchemas.Schema.TryGetAttribute("attributes", out var attributes);
        ScimAttributeDefinition? characteristic = null;
        var hasCharacteristic = attributes?.TryGetSubAttribute("referenceTypes", out characteristic);

        // Assert
        Assert.True(found);
        Assert.True(hasCharacteristic);
        Assert.True(characteristic?.MultiValued);
        Assert.False(characteristic?.Required);
    }

    [Fact]
    public void AttributeConstructor_NullCanonicalValueFromHostConfiguration_ThrowsForCanonicalValues()
    {
        // Arrange
        var values = Assert.IsType<string[]>(
            JsonSerializer.Deserialize<string[]>("""["office",null]"""),
            exactMatch: false);

        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition(
            "contactKind",
            ScimAttributeType.Text,
            canonicalValues: values));

        // Assert
        var rejection = Assert.IsType<ArgumentException>(error);
        Assert.Equal("canonicalValues", rejection.ParamName);
    }

    [Fact]
    public void AttributeConstructor_CanonicalValuesChangedAfterwards_KeepsOriginalValues()
    {
        // Arrange
        string[] labels = ["office", "mobile"];
        var custom = ContactKind(labels);

        // Act
        labels[0] = "changed";

        // Assert
        Assert.Equal("office", custom.CanonicalValues[0]);
    }

    [Fact]
    public void AttributeConstructor_ExplicitCharacteristics_ExposesEachOfThem()
    {
        // Act
        var custom = ContactKind(["office", "mobile"]);

        // Assert
        Assert.True(custom.Required);
        Assert.True(custom.CaseExact);
        Assert.Equal(ScimMutability.Immutable, custom.Mutability);
        Assert.Equal(ScimReturned.Request, custom.Returned);
        Assert.Equal(ScimUniqueness.Server, custom.Uniqueness);
    }

    [Fact]
    public void TryResolveAttribute_NameWithDollarSignInOtherCase_ReturnsRegisteredAttribute()
    {
        // Arrange
        var custom = ContactKind(["office", "mobile"]);
        var registry = new ScimSchemaRegistry([new ScimSchemaDefinition(SchemaId, null, [custom])]);

        // Act
        var found = registry.TryResolveAttribute(SchemaId, "contact$KIND", null, out var resolved);

        // Assert
        Assert.True(found);
        Assert.Same(custom, resolved);
    }

    [Theory]
    [InlineData(ScimAttributeType.Text, false)]
    [InlineData(ScimAttributeType.Boolean, null)]
    [InlineData(ScimAttributeType.FractionalNumber, null)]
    [InlineData(ScimAttributeType.WholeNumber, null)]
    [InlineData(ScimAttributeType.DateTime, null)]
    [InlineData(ScimAttributeType.Binary, true)]
    [InlineData(ScimAttributeType.Reference, true)]
    public void AttributeConstructor_TypeOnly_UsesDefaultCharacteristicsOfThatType(
        ScimAttributeType type,
        bool? expectedCaseExact
    )
    {
        // Act
        var attribute = new ScimAttributeDefinition("custom", type);

        // Assert
        Assert.Equal(expectedCaseExact, attribute.CaseExact);
        Assert.Equal(ScimReturned.Default, attribute.Returned);
        Assert.Equal(ScimMutability.ReadWrite, attribute.Mutability);
        Assert.False(attribute.MultiValued);
        Assert.False(attribute.Required);
        Assert.Equal(ScimUniqueness.None, attribute.Uniqueness);
        Assert.Empty(attribute.CanonicalValues);
    }

    [Theory]
    [InlineData(ScimAttributeType.Text, "string")]
    [InlineData(ScimAttributeType.FractionalNumber, "decimal")]
    [InlineData(ScimAttributeType.WholeNumber, "integer")]
    [InlineData(ScimAttributeType.DateTime, "dateTime")]
    [InlineData(ScimAttributeType.Boolean, "boolean")]
    [InlineData(ScimAttributeType.Binary, "binary")]
    [InlineData(ScimAttributeType.Reference, "reference")]
    [InlineData(ScimAttributeType.Complex, "complex")]
    public void GetWireName_AttributeType_ReturnsPublishedKeyword(
        ScimAttributeType type,
        string keyword
    )
    {
        // Act
        var wireName = type.GetWireName();

        // Assert
        Assert.Equal(keyword, wireName);
    }

    [Fact]
    public void AttributeConstructor_WholeNumberWithExplicitCaseFlag_KeepsFlagForDiscovery()
    {
        // Act
        var passKey = new ScimAttributeDefinition("key", ScimAttributeType.WholeNumber, caseExact: false);

        // Assert
        Assert.False(passKey.CaseExact);
    }

    [Fact]
    public void SchemaConstructor_ComplexAttributeNestedTwoLevels_ThrowsArgumentException()
    {
        // Arrange
        var record = new ScimAttributeDefinition("record", ScimAttributeType.Complex, subAttributes: [TextField()]);
        var nested = new ScimAttributeDefinition("nested", ScimAttributeType.Complex, subAttributes: [record]);

        // Act
        var error = Record.Exception(() => new ScimSchemaDefinition(SchemaId, null, [nested]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void AttributeConstructor_SubAttributesOnScalarType_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition(
            "bad",
            ScimAttributeType.Text,
            subAttributes: [TextField()]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void AttributeConstructor_ComplexTypeWithoutSubAttributes_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition("empty", ScimAttributeType.Complex));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void AttributeConstructor_BinaryTypeDeclaredCaseInsensitive_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition(
            "binary",
            ScimAttributeType.Binary,
            caseExact: false));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void SchemaConstructor_RootAttributeNamedLikeReferenceMember_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => new ScimSchemaDefinition(
            SchemaId,
            null,
            [new ScimAttributeDefinition("$ref", ScimAttributeType.Reference)]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void RegistryConstructor_SchemaIdsDifferingOnlyInCase_ThrowsArgumentException()
    {
        // Arrange
        var field = TextField();

        // Act
        var error = Record.Exception(() => new ScimSchemaRegistry(
        [
            new ScimSchemaDefinition(SchemaId, null, [field]),
            new ScimSchemaDefinition(SchemaId.ToUpperInvariant(), null, [field]),
        ]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(ScimAttributeType.Boolean)]
    [InlineData(ScimAttributeType.DateTime)]
    [InlineData(ScimAttributeType.Binary)]
    public void AttributeConstructor_ScalarTypeWithoutUniquenessSupport_DefaultsToNoUniqueness(
        ScimAttributeType type
    )
    {
        // Act
        var attribute = new ScimAttributeDefinition("field", type);

        // Assert
        Assert.Equal(ScimUniqueness.None, attribute.Uniqueness);
    }

    [Theory]
    [InlineData(ScimAttributeType.Boolean, ScimUniqueness.Server)]
    [InlineData(ScimAttributeType.Boolean, ScimUniqueness.Global)]
    [InlineData(ScimAttributeType.DateTime, ScimUniqueness.Server)]
    [InlineData(ScimAttributeType.DateTime, ScimUniqueness.Global)]
    [InlineData(ScimAttributeType.Binary, ScimUniqueness.Server)]
    [InlineData(ScimAttributeType.Binary, ScimUniqueness.Global)]
    public void AttributeConstructor_UniquenessClaimOnScalarTypeWithoutSupport_ThrowsArgumentException(
        ScimAttributeType type,
        ScimUniqueness uniqueness
    )
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition("field", type, uniqueness: uniqueness));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void TryGetSubAttribute_DescriptorOfComplexDescriptorInOtherCase_ReturnsDeclaredAttribute()
    {
        // Arrange
        var name = new ScimAttributeDefinition("name", ScimAttributeType.Text);
        var descriptor = new ScimAttributeDefinition(
            "subAttributes",
            ScimAttributeType.Complex,
            multiValued: true,
            subAttributes: [name]);

        var attributes = new ScimAttributeDefinition(
            "attributes",
            ScimAttributeType.Complex,
            multiValued: true,
            subAttributes: [name, descriptor]);

        var schema = new ScimSchemaDefinition("urn:ietf:params:scim:schemas:core:2.0:Schema", "Schema", [attributes]);

        // Act
        var hasRoot = schema.TryGetAttribute("ATTRIBUTES", out var root);
        ScimAttributeDefinition? child = null;
        ScimAttributeDefinition? resolved = null;
        var hasChild = root?.TryGetSubAttribute("subattributes", out child);
        var hasName = child?.TryGetSubAttribute("name", out resolved);

        // Assert
        Assert.True(hasRoot);
        Assert.True(hasChild);
        Assert.True(hasName);
        Assert.Same(name, resolved);
    }

    public static TheoryData<bool, string[]?> UndeclaredReferenceTargets() => new()
    {
        { false, null },
        { false, [] },
        { false, [string.Empty] },
        { false, ["uri", " "] },
        { true, null },
        { true, [] },
        { true, [string.Empty] },
        { true, ["uri", " "] },
    };

    private static ScimSchemaRegistry MemberRegistry(
        out ScimAttributeDefinition member,
        out ScimAttributeDefinition reference
    )
    {
        reference = new ScimAttributeDefinition("$REF", ScimAttributeType.Reference, referenceTypes: ["Group"]);
        member = new ScimAttributeDefinition(
            "members",
            ScimAttributeType.Complex,
            multiValued: true,
            subAttributes: [reference]);

        return new ScimSchemaRegistry([new ScimSchemaDefinition(SchemaId, "people", [member])]);
    }

    private static ScimAttributeDefinition ContactKind(
        string[] labels
    ) => new(
        "contact$Kind",
        ScimAttributeType.Text,
        required: true,
        caseExact: true,
        mutability: ScimMutability.Immutable,
        returned: ScimReturned.Request,
        uniqueness: ScimUniqueness.Server,
        canonicalValues: labels);

    private static ScimAttributeDefinition TextField() => new("value", ScimAttributeType.Text);
}
