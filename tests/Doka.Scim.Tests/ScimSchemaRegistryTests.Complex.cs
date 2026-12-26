namespace Doka.Scim.Tests;

public sealed partial class ScimSchemaRegistryTests
{
    [Fact]
    public void AttributeConstructor_ComplexType_HasNoCaseExactOrUniqueness()
    {
        // Act
        var attribute = new ScimAttributeDefinition("record", ScimAttributeType.Complex, subAttributes: [TextField()]);

        // Assert
        Assert.Null(attribute.CaseExact);
        Assert.Equal(ScimUniqueness.None, attribute.Uniqueness);
    }

    [Theory]
    [InlineData(ScimUniqueness.Server)]
    [InlineData(ScimUniqueness.Global)]
    public void AttributeConstructor_UniquenessClaimOnComplexType_ThrowsArgumentException(
        ScimUniqueness uniqueness
    )
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition(
            "record",
            ScimAttributeType.Complex,
            uniqueness: uniqueness,
            subAttributes: [TextField()]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void AttributeConstructor_ListWithThePredefinedSubAttributes_KeepsThem()
    {
        // Act
        var list = new ScimAttributeDefinition(
            "contacts",
            ScimAttributeType.Complex,
            multiValued: true,
            subAttributes:
            [
                TextField(), new ScimAttributeDefinition("type", ScimAttributeType.Text),
                new ScimAttributeDefinition("display", ScimAttributeType.Text),
                new ScimAttributeDefinition("primary", ScimAttributeType.Boolean),
            ]);

        // Assert
        Assert.Equal(4, list.SubAttributes.Length);
    }

    [Fact]
    public void AttributeConstructor_SingularRecordWithATextPrimary_KeepsIt()
    {
        // Act
        var record = new ScimAttributeDefinition(
            "record",
            ScimAttributeType.Complex,
            subAttributes: [new ScimAttributeDefinition("primary", ScimAttributeType.Text)]);

        // Assert
        Assert.Equal(
            ScimAttributeType.Text,
            Assert.Single(record.SubAttributes)
                .Type);
    }

    [Theory]
    [InlineData("primary", ScimAttributeType.Text, false)]
    [InlineData("Primary", ScimAttributeType.Boolean, true)]
    [InlineData("type", ScimAttributeType.Boolean, false)]
    [InlineData("type", ScimAttributeType.Text, true)]
    [InlineData("display", ScimAttributeType.DateTime, false)]
    [InlineData("DISPLAY", ScimAttributeType.Text, true)]
    [InlineData("$ref", ScimAttributeType.Text, false)]
    public void AttributeConstructor_ListRedefiningAPredefinedSubAttribute_ThrowsArgumentException(
        string name,
        ScimAttributeType type,
        bool multiValued
    )
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition(
            "contacts",
            ScimAttributeType.Complex,
            multiValued: true,
            subAttributes: [TextField(), new ScimAttributeDefinition(name, type, multiValued)]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void AttributeConstructor_ListWithSeveralTargetsPerElement_ThrowsArgumentExceptionNamingTheRule()
    {
        // Arrange
        var targets = new ScimAttributeDefinition(
            "$ref",
            ScimAttributeType.Reference,
            multiValued: true,
            referenceTypes: ["User"]);

        // Act
        var error = Record.Exception(() => ListWith(targets));

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.StartsWith(
            "The sub-attributes primary, type, display and $ref of a list",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AttributeConstructor_ListDisplayWithoutAMutability_IsImmutable()
    {
        // Act
        var list = ListWith(new ScimAttributeDefinition("display", ScimAttributeType.Text));

        // Assert
        Assert.Equal(
            ScimMutability.Immutable,
            Assert.Single(list.SubAttributes)
                .Mutability);
    }

    [Theory]
    [InlineData(ScimMutability.ReadWrite)]
    [InlineData(ScimMutability.ReadOnly)]
    public void AttributeConstructor_ListDisplayWithAMutability_KeepsIt(
        ScimMutability declared
    )
    {
        // Act
        var list = ListWith(new ScimAttributeDefinition("display", ScimAttributeType.Text, mutability: declared));

        // Assert
        Assert.Equal(
            declared,
            Assert.Single(list.SubAttributes)
                .Mutability);
    }

    [Fact]
    public void AttributeConstructor_ListDisplayWithoutAMutability_KeepsItsOtherCharacteristics()
    {
        // Act
        var list = ListWith(
            new ScimAttributeDefinition(
                "Display",
                ScimAttributeType.Text,
                required: true,
                caseExact: true,
                returned: ScimReturned.Request,
                description: "Label of the entry.",
                canonicalValues: ["a"]));

        // Assert
        var display = Assert.Single(list.SubAttributes);
        Assert.Equal(
            ("Display", true, true, ScimReturned.Request, "Label of the entry.", "a"),
            (display.Name, display.Required, display.CaseExact, display.Returned, display.Description,
                Assert.Single(display.CanonicalValues)));
    }

    [Fact]
    public void AttributeConstructor_SingularRecordWithADisplay_IsReadWrite()
    {
        // Act
        var record = new ScimAttributeDefinition(
            "record",
            ScimAttributeType.Complex,
            subAttributes: [new ScimAttributeDefinition("display", ScimAttributeType.Text)]);

        // Assert
        Assert.Equal(
            ScimMutability.ReadWrite,
            Assert.Single(record.SubAttributes)
                .Mutability);
    }

    private static ScimAttributeDefinition ListWith(
        ScimAttributeDefinition child
    ) => new("contacts", ScimAttributeType.Complex, multiValued: true, subAttributes: [child]);
}
