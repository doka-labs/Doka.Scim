using System.Text.Json;
using Doka.Scim.Protocol.Projection;

namespace Doka.Scim.Protocol.Tests.Projection;

public sealed partial class ScimResourceProjectionTests
{
    private const string DetailsSchema = "urn:example:extension";

    private const string AssetWithDetails = """
        {"id":"test","schemas":["urn:example:asset","urn:example:extension"],
         "urn:example:extension":{"items":[{"serial":"abc","notes":"private","secret":"protected"},{"notes":"alone"}],
         "internalData":{"serial":"unreturnable"}}}
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_ClientProjectionNotNamingTheAlwaysChild_ReturnsOnlyTheAlwaysChildOfItsItems(
        bool include
    )
    {
        // Arrange
        using var data = JsonDocument.Parse(AssetWithDetails);
        var projection = ProjectDetails(include, null);

        // Act
        var result = Assert
            .IsType<JsonNode>(
                projection
                    .Apply(data.RootElement)[DetailsSchema],
                exactMatch: false)
            .AsObject();

        // Assert
        Assert.False(result.ContainsKey("internalData"));
        var only = Assert
            .IsType<JsonNode>(
                Assert.Single(
                    Assert
                        .IsType<JsonNode>(result["items"], exactMatch: false)
                        .AsArray()),
                exactMatch: false)
            .AsObject();

        Assert.Single(only);
        Assert.Equal(
            "abc",
            Assert
                .IsType<JsonNode>(only["serial"], exactMatch: false)
                .GetValue<string>());
    }

    [Theory]
    [InlineData(true, "items")]
    [InlineData(true, "items.serial")]
    [InlineData(false, "items")]
    [InlineData(false, "items.serial")]
    public void IncludesField_AlwaysChildOrItsParentUnderClientProjection_ReturnsTrue(
        bool include,
        string path
    )
    {
        // Arrange
        var projection = ProjectDetails(include, null);

        // Act
        var included = projection.IncludesField(DetailsSchema, path);

        // Assert
        Assert.True(included);
    }

    [Theory]
    [InlineData(true, "items.notes")]
    [InlineData(true, "items.secret")]
    [InlineData(true, "internalData.serial")]
    [InlineData(false, "items.notes")]
    [InlineData(false, "items.secret")]
    [InlineData(false, "internalData.serial")]
    public void IncludesField_SiblingOrNeverReturnedMemberUnderClientProjection_ReturnsFalse(
        bool include,
        string path
    )
    {
        // Arrange
        var projection = ProjectDetails(include, null);

        // Act
        var included = projection.IncludesField(DetailsSchema, path);

        // Assert
        Assert.False(included);
    }

    [Theory]
    [InlineData(true, DetailsSchema)]
    [InlineData(true, "items")]
    [InlineData(true, "items.serial")]
    [InlineData(false, DetailsSchema)]
    [InlineData(false, "items")]
    [InlineData(false, "items.serial")]
    public void Apply_AlwaysChildOrOneOfItsContainersDenied_OmitsTheExtension(
        bool include,
        string denied
    )
    {
        // Arrange
        using var data = JsonDocument.Parse(AssetWithDetails);
        var restricted = ProjectDetails(include, denied);

        // Act
        var result = restricted.Apply(data.RootElement);

        // Assert
        Assert.False(result.ContainsKey(DetailsSchema));
    }

    [Theory]
    [InlineData(true, DetailsSchema)]
    [InlineData(true, "items")]
    [InlineData(true, "items.serial")]
    [InlineData(false, DetailsSchema)]
    [InlineData(false, "items")]
    [InlineData(false, "items.serial")]
    public void IncludesField_AlwaysChildOrOneOfItsContainersDenied_ReturnsFalse(
        bool include,
        string denied
    )
    {
        // Arrange
        var restricted = ProjectDetails(include, denied);

        // Act
        var included = restricted.IncludesField(DetailsSchema, "items.serial");

        // Assert
        Assert.False(included);
    }

    [Theory]
    [InlineData(true, DetailsSchema)]
    [InlineData(true, "items")]
    [InlineData(true, "items.serial")]
    [InlineData(false, DetailsSchema)]
    [InlineData(false, "items")]
    [InlineData(false, "items.serial")]
    public void Shape_AlwaysChildOrOneOfItsContainersDenied_DiffersFromTheShapeWithoutDenial(
        bool include,
        string denied
    )
    {
        // Arrange
        var projection = ProjectDetails(include, null);
        var restricted = ProjectDetails(include, denied);

        // Act
        var shape = restricted.Shape;

        // Assert
        Assert.NotEqual(projection.Shape, shape);
    }

    private static ScimResourceProjection ProjectDetails(
        bool include,
        string? denied
    ) => new(
        AssetWithDetailsExtension(),
        name => name != denied,
        (_, path) => path != denied,
        attributes: include
            ? ["id"]
            : null,
        excludedAttributes: include
            ? null
            : [DetailsSchema + ":items"]);

    private static ScimResourceTypeDefinition AssetWithDetailsExtension() => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition("urn:example:asset", "Asset", []),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    DetailsSchema,
                    "Details",
                    [
                        new ScimAttributeDefinition(
                            "items",
                            ScimAttributeType.Complex,
                            multiValued: true,
                            subAttributes:
                            [
                                new ScimAttributeDefinition(
                                    "serial",
                                    ScimAttributeType.Text,
                                    returned: ScimReturned.Always),
                                new ScimAttributeDefinition("notes", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "secret",
                                    ScimAttributeType.Text,
                                    returned: ScimReturned.Never),
                            ]),
                        new ScimAttributeDefinition(
                            "internalData",
                            ScimAttributeType.Complex,
                            returned: ScimReturned.Never,
                            subAttributes:
                            [
                                new ScimAttributeDefinition(
                                    "serial",
                                    ScimAttributeType.Text,
                                    returned: ScimReturned.Always),
                            ]),
                    ]),
                false),
        ]);
}
