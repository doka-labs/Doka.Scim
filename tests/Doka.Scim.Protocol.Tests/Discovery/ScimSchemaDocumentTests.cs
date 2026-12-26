using Doka.Scim.Protocol.Discovery;

namespace Doka.Scim.Protocol.Tests.Discovery;

public sealed class ScimSchemaDocumentTests
{
    private static readonly Uri s_location = new("https://example.test/Schemas/urn:example:schema");

    [Fact]
    public void CreateAuthorized_EmptySchemaWithAttributesMetadataGranted_ReturnsDocumentWithEmptyAttributes()
    {
        // Arrange
        var schema = Schema(true);

        // Act
        var document = ScimSchemaDocument.CreateAuthorized(schema, s_location, _ => false, _ => true);

        // Assert
        Assert.NotNull(document);
        Assert.Empty(
            Assert
                .IsType<JsonNode>(document["attributes"], exactMatch: false)
                .AsArray());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void CreateAuthorized_AttributesMetadataDeniedOrEveryAttributeHidden_ReturnsNull(
        bool emptyDefinition,
        bool grantAttributes
    )
    {
        // Arrange
        var schema = Schema(emptyDefinition);

        // Act
        var document = ScimSchemaDocument.CreateAuthorized(
            schema,
            s_location,
            _ => false,
            field => field != "attributes" || grantAttributes);

        // Assert
        Assert.Null(document);
    }

    [Fact]
    public void Create_ListDisplayWithoutAMutability_PublishesImmutable()
    {
        // Arrange
        var schema = new ScimSchemaDefinition(
            "urn:example:schema",
            "Example",
            [
                new ScimAttributeDefinition(
                    "contacts",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes: [new ScimAttributeDefinition("display", ScimAttributeType.Text)]),
            ]);

        // Act
        var document = ScimSchemaDocument.Create(schema, s_location, _ => true);

        // Assert
        Assert.Equal("immutable", (string?)document["attributes"]?[0]?["subAttributes"]?[0]?["mutability"]);
    }

    private static ScimSchemaDefinition Schema(
        bool emptyDefinition
    ) => new(
        "urn:example:schema",
        "Example",
        emptyDefinition
            ? []
            : [new ScimAttributeDefinition("label", ScimAttributeType.Text)]);
}
