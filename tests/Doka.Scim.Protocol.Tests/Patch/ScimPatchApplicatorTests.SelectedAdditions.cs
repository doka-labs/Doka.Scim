using System.Linq;
using System.Text.Json;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string KindedRoutes = """{"schemas":["urn:example:asset"],"routes":[{"kind":"work","label":"one"},"""
        + """{"kind":"home","label":"untouched"},{"kind":"work"}]}""";

    private static readonly ScimResourceTypeDefinition s_kindedRoutes = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("kind", ScimAttributeType.Text),
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("note", ScimAttributeType.Text),
                    ]),
            ]));

    [Theory]
    [InlineData(
        "note",
        """[{"kind":"work","label":"one","note":"added"},{"kind":"home","label":"untouched"},"""
        + """{"kind":"work","note":"added"}]""")]
    [InlineData(
        "label",
        """[{"kind":"work","label":"added"},{"kind":"home","label":"untouched"},{"kind":"work","label":"added"}]""")]
    public void Apply_AdditionOfAChildToSeveralSelectedRecords_SetsItOnEveryMatchAndNoOther(
        string child,
        string expected
    )
    {
        // Arrange
        var operation = $$"""{"op":"add","path":"routes[kind eq \"work\"].{{child}}","value":"added"}""";

        // Act
        var result = Apply(KindedRoutes, s_kindedRoutes, operation);

        // Assert
        using var wanted = JsonDocument.Parse(expected);
        Assert.Equal(
            wanted
                .RootElement
                .EnumerateArray()
                .Select(Canonical),
            result
                .Resource
                .GetProperty("routes")
                .EnumerateArray()
                .Select(Canonical));
    }

    [Fact]
    public void Apply_AdditionOfAChildToASelectionWithoutAMatch_ThrowsNoTarget()
    {
        // Arrange
        const string operation = """{"op":"add","path":"routes[kind eq \"none\"].note","value":"added"}""";

        // Act
        var error = Record.Exception(() => Apply(KindedRoutes, s_kindedRoutes, operation));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal("No current value matches the PATCH selector.", failure.Message);
    }

    private static string Canonical(
        JsonElement record
    ) => string.Join(
        ';',
        record
            .EnumerateObject()
            .Select(member => member.Name + "=" + member.Value.GetRawText())
            .Order(StringComparer.Ordinal));
}
