using System.Text.Json;
using Doka.Scim.Protocol.Projection;

namespace Doka.Scim.Protocol.Tests.Projection;

public sealed partial class ScimResourceProjectionTests
{
    public static TheoryData<string> ObjectsInsidePrimitiveFields() =>
    [
        """{"label":{"private":"unregistered"}}""",
        """{"tags":["ok",{"private":"unregistered"}]}""",
    ];

    public static TheoryData<ScimAttributeType, string> NumbersViolatingTheDeclaredType() => new()
    {
        { ScimAttributeType.WholeNumber, """{"amount":1.0}""" },
        { ScimAttributeType.WholeNumber, """{"amounts":[123456789012345678901234567890,1.0]}""" },
        { ScimAttributeType.WholeNumber, """{"amount":1e2}""" },
        { ScimAttributeType.WholeNumber, """{"amounts":[-0,1e2]}""" },
        { ScimAttributeType.FractionalNumber, """{"amount":1}""" },
        { ScimAttributeType.FractionalNumber, """{"amounts":[1.000,1]}""" },
        { ScimAttributeType.FractionalNumber, """{"amount":1e2}""" },
        { ScimAttributeType.FractionalNumber, """{"amounts":[1.0e2,1e2]}""" },
    };

    [Theory]
    [MemberData(nameof(ObjectsInsidePrimitiveFields))]
    public void Apply_ObjectInsideGrantedPrimitiveField_ThrowsUnavailableWithoutEchoingTheValue(
        string json
    )
    {
        // Arrange
        using var data = JsonDocument.Parse(json);
        var allowed = new ScimResourceProjection(LabelAndTagsAsset(), _ => true, (_, _) => true);
        var resource = data.RootElement;

        // Act
        var error = Record.Exception(() => allowed.Apply(resource));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, protocolError.Status);
        Assert.DoesNotContain("unregistered", protocolError.Message);
    }

    [Theory]
    [MemberData(nameof(ObjectsInsidePrimitiveFields))]
    public void Apply_ObjectInsideDeniedPrimitiveField_ReturnsOnlyTheGrantedMember(
        string json
    )
    {
        // Arrange
        using var data = JsonDocument.Parse(json);
        var restricted = new ScimResourceProjection(
            LabelAndTagsAsset(),
            _ => true,
            (_, path) => path is "schemas" or "id");

        // Act
        var result = restricted.Apply(data.RootElement);

        // Assert
        Assert.Single(result);
    }

    [Theory]
    [MemberData(nameof(NumbersViolatingTheDeclaredType))]
    public void Apply_GrantedNumberViolatingTheDeclaredType_ThrowsUnavailable(
        ScimAttributeType type,
        string json
    )
    {
        // Arrange
        using var data = JsonDocument.Parse(json);
        var allowed = new ScimResourceProjection(AmountAsset(type), _ => true, (_, _) => true);
        var resource = data.RootElement;

        // Act
        var error = Record.Exception(() => allowed.Apply(resource));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, protocolError.Status);
    }

    [Theory]
    [MemberData(nameof(NumbersViolatingTheDeclaredType))]
    public void Apply_DeniedNumberViolatingTheDeclaredType_ReturnsOnlyTheGrantedMember(
        ScimAttributeType type,
        string json
    )
    {
        // Arrange
        using var data = JsonDocument.Parse(json);
        var restricted = new ScimResourceProjection(
            AmountAsset(type),
            _ => true,
            (_, path) => path is "schemas" or "id");

        // Act
        var result = restricted.Apply(data.RootElement);

        // Assert
        Assert.Single(result);
    }

    [Theory]
    [InlineData(ScimAttributeType.WholeNumber, "123456789012345678901234567890")]
    [InlineData(ScimAttributeType.WholeNumber, "-0")]
    [InlineData(ScimAttributeType.FractionalNumber, "1.000")]
    [InlineData(ScimAttributeType.FractionalNumber, "1.0e2")]
    public void Apply_NumberMatchingTheDeclaredType_KeepsTheOriginalNumberToken(
        ScimAttributeType type,
        string valid
    )
    {
        // Arrange
        using var correct = JsonDocument.Parse($$$"""{"amount":{{{valid}}},"amounts":[{{{valid}}}]}""");
        var allowed = new ScimResourceProjection(AmountAsset(type), _ => true, (_, _) => true);

        // Act
        var selected = allowed.Apply(correct.RootElement);

        // Assert
        Assert.Equal(
            valid,
            Assert
                .IsType<JsonNode>(selected["amount"], exactMatch: false)
                .ToJsonString());

        Assert.Equal(
            valid,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(selected["amounts"], exactMatch: false)[0],
                    exactMatch: false)
                .ToJsonString());
    }

    [Theory]
    [InlineData(ScimAttributeType.DateTime, "2024-02-29T12:34:56.000+01:00", "2025-02-29T12:34:56Z")]
    [InlineData(ScimAttributeType.Reference, "../Users/42", "not a URI")]
    [InlineData(ScimAttributeType.Reference, "https://example.test/Users/42", "urn:example:42")]
    [InlineData(ScimAttributeType.Binary, "/w==", "-w==")]
    public void Apply_GrantedListWithValueViolatingTheScalarContract_ThrowsUnavailable(
        ScimAttributeType type,
        string valid,
        string invalid
    )
    {
        // Arrange
        var allowed = new ScimResourceProjection(ValuesAsset(type), _ => true, (_, _) => true);
        var bad = JsonSerializer.SerializeToElement(new { values = new[] { valid, invalid } });

        // Act
        var error = Record.Exception(() => allowed.Apply(bad));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, protocolError.Status);
    }

    [Theory]
    [InlineData(ScimAttributeType.DateTime, "2024-02-29T12:34:56.000+01:00", "2025-02-29T12:34:56Z")]
    [InlineData(ScimAttributeType.Reference, "../Users/42", "not a URI")]
    [InlineData(ScimAttributeType.Reference, "https://example.test/Users/42", "urn:example:42")]
    [InlineData(ScimAttributeType.Binary, "/w==", "-w==")]
    public void Apply_DeniedListWithValueViolatingTheScalarContract_OmitsTheList(
        ScimAttributeType type,
        string valid,
        string invalid
    )
    {
        // Arrange
        var restricted = new ScimResourceProjection(ValuesAsset(type), _ => true, (_, path) => path != "values");
        var bad = JsonSerializer.SerializeToElement(new { values = new[] { valid, invalid } });

        // Act
        var result = restricted.Apply(bad);

        // Assert
        Assert.False(result.ContainsKey("values"));
    }

    [Theory]
    [InlineData(ScimAttributeType.DateTime, "2024-02-29T12:34:56.000+01:00")]
    [InlineData(ScimAttributeType.Reference, "../Users/42")]
    [InlineData(ScimAttributeType.Reference, "https://example.test/Users/42")]
    [InlineData(ScimAttributeType.Binary, "/w==")]
    public void Apply_GrantedListMatchingTheScalarContract_KeepsTheValue(
        ScimAttributeType type,
        string valid
    )
    {
        // Arrange
        var allowed = new ScimResourceProjection(ValuesAsset(type), _ => true, (_, _) => true);
        var good = JsonSerializer.SerializeToElement(new { values = new[] { valid } });

        // Act
        var result = allowed.Apply(good);

        // Assert
        Assert.Equal(
            valid,
            (string?)Assert
                .IsType<JsonNode>(result["values"], exactMatch: false)[0]);
    }

    private static ScimResourceTypeDefinition LabelAndTagsAsset() => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true),
            ]));

    private static ScimResourceTypeDefinition AmountAsset(
        ScimAttributeType type
    ) => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition("amount", type),
                new ScimAttributeDefinition("amounts", type, multiValued: true),
            ]));

    private static ScimResourceTypeDefinition ValuesAsset(
        ScimAttributeType type
    ) => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "values",
                    type,
                    multiValued: true,
                    referenceTypes: type == ScimAttributeType.Reference
                        ? ["User"]
                        : null),
            ]));
}
