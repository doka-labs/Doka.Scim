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

    private static ScimSchemaDefinition Schema(
        bool emptyDefinition
    ) => new(
        "urn:example:schema",
        "Example",
        emptyDefinition
            ? []
            : [new ScimAttributeDefinition("label", ScimAttributeType.Text)]);
}
