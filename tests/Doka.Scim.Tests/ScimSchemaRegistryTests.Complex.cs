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
}
