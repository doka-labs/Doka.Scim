using System.Collections.Generic;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimServerValueTests
{
    private static readonly ScimResourceTypeDefinition s_item = new(
        "Item",
        "/Items",
        new ScimSchemaDefinition(
            "urn:example:item",
            "Item",
            [
                new ScimAttributeDefinition(
                    "rows",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "value",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly,
                            returned: ScimReturned.Never),
                        new ScimAttributeDefinition(
                            "primary",
                            ScimAttributeType.Boolean,
                            mutability: ScimMutability.ReadOnly,
                            returned: ScimReturned.Never),
                    ]),
            ]));

    [Fact]
    public void ValidateServerList_DistinctSealedValuesAndOnePrimary_DoesNotThrow()
    {
        // Arrange
        var rows = TwoWorkRows();
        var values = SealedValues();

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.ValidateServerList(
            s_item,
            rows,
            values,
            s_evaluator));

        // Assert
        Assert.Null(error);
        Assert.False(
            rows
                .GetProperty("rows")[0]
                .TryGetProperty("value", out _));
    }

    [Fact]
    public void ValidateServerList_SealedValuesMarkingTwoPrimaries_ThrowsScimProtocolException()
    {
        // Arrange
        var rows = TwoWorkRows();
        var values = SealedValues();
        values["/rows/1/primary"] = Element("true");

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.ValidateServerList(
            s_item,
            rows,
            values,
            s_evaluator));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.False(
            rows
                .GetProperty("rows")[0]
                .TryGetProperty("value", out _));
    }

    [Fact]
    public void ValidateServerList_SealedValuesRepeatingAListIdentity_ThrowsScimProtocolException()
    {
        // Arrange
        var rows = TwoWorkRows();
        var values = SealedValues();
        values["/rows/1/value"] = values["/rows/0/value"];

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.ValidateServerList(
            s_item,
            rows,
            values,
            s_evaluator));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.False(
            rows
                .GetProperty("rows")[0]
                .TryGetProperty("value", out _));
    }

    private static JsonElement TwoWorkRows()
        => Element("""{"schemas":["urn:example:item"],"rows":[{"type":"work"},{"type":"work"}]}""");

    private static Dictionary<string, JsonElement> SealedValues() => new()
    {
        ["/rows/0/value"] = Element("\"first\""),
        ["/rows/1/value"] = Element("\"second\""),
        ["/rows/0/primary"] = Element("true"),
        ["/rows/1/primary"] = Element("false"),
    };
}
