using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    private static readonly string[] s_schemaIds = ["urn:example:Entry"];

    private static readonly ScimResourceTypeDefinition s_type = new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:Entry",
            "Entry",
            [
                new ScimAttributeDefinition("name", ScimAttributeType.Text, required: true),
                new ScimAttributeDefinition("active", ScimAttributeType.Boolean),
                new ScimAttributeDefinition("points", ScimAttributeType.WholeNumber),
                new ScimAttributeDefinition("cost", ScimAttributeType.FractionalNumber),
                new ScimAttributeDefinition("validFrom", ScimAttributeType.DateTime),
                new ScimAttributeDefinition("payload", ScimAttributeType.Binary),
                new ScimAttributeDefinition("link", ScimAttributeType.Reference, referenceTypes: ["uri"]),
                new ScimAttributeDefinition(
                    "pin",
                    ScimAttributeType.Text,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never),
                new ScimAttributeDefinition(
                    "addresses",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("line", ScimAttributeType.Text, required: true),
                        new ScimAttributeDefinition(
                            "marker",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition("primary", ScimAttributeType.Boolean),
                    ]),
                new ScimAttributeDefinition(
                    "note",
                    ScimAttributeType.Complex,
                    subAttributes: [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
            ]),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    "urn:example:X",
                    "X",
                    [new ScimAttributeDefinition("name", ScimAttributeType.Text, required: true)]),
                false),
        ]);

    [Fact]
    public void Parse_FullInput_RetainsPrimitiveTypesAndCanonicalAttributeNames()
    {
        // Arrange
        const string body = """{"schemas":"""
            + """["urn:example:Entry"],"NAME":"A","ACTIVE":true,"points":9999999999999999999999999,"cost":2."""
            + """50,"validFrom":"2024-02-29T24:00:00Z","payload":"YQ","link":"../Users/1"}""";

        // Act
        var input = Parse(body);

        // Assert
        Assert.Equal(
            "A",
            input
                .WritableAttributes
                .GetProperty("name")
                .GetString());

        Assert.True(
            input
                .WritableAttributes
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(
            "9999999999999999999999999",
            input
                .WritableAttributes
                .GetProperty("points")
                .GetRawText());

        Assert.Equal(
            "2.50",
            input
                .WritableAttributes
                .GetProperty("cost")
                .GetRawText());

        Assert.Equal(
            "YQ",
            input
                .WritableAttributes
                .GetProperty("payload")
                .GetString());
    }

    [Fact]
    public void Parse_WriteOnlyAndReadOnlyMembers_SegregatesTheWriteOnlyValueAndIgnoresTheReadOnlyOnes()
    {
        // Arrange
        const string body = """
            {"schemas":["urn:example:Entry"],"name":"A","meta":"ignored","id":"client-id",
            "PIN":"credential-test-only","addresses":[{"LINE":"a","marker":"ignored"}]}
            """;

        // Act
        var input = Parse(body);

        // Assert
        var writable = input.WritableAttributes;
        Assert.False(writable.TryGetProperty("pin", out _));
        Assert.False(writable.TryGetProperty("id", out _));
        Assert.False(writable.TryGetProperty("meta", out _));
        Assert.False(
            writable
                .GetProperty("addresses")[0]
                .TryGetProperty("marker", out _));

        var secret = Assert.Single(input.GetWriteOnlyValues());
        Assert.Equal("/pin", secret.Path);
        Assert.Equal(
            "credential-test-only",
            secret
                .GetValue()
                .GetString());

        Assert.DoesNotContain("credential-test-only", JsonSerializer.Serialize(input), StringComparison.Ordinal);
        Assert.DoesNotContain("credential-test-only", JsonSerializer.Serialize(secret), StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_NullEmptyAndMissingMembers_RetainsEachFormForTheWriteProcessor()
    {
        // Arrange
        const string body = """{"schemas":["urn:example:Entry"],"name":"A","active":null,"addresses":[],"note":{}}""";

        // Act
        var value = Parse(body)
            .WritableAttributes;

        // Assert
        Assert.Equal(
            JsonValueKind.Null,
            value.GetProperty("active")
                .ValueKind);

        Assert.Equal(
            0,
            value
                .GetProperty("addresses")
                .GetArrayLength());

        Assert.Empty(
            value
                .GetProperty("note")
                .EnumerateObject());

        Assert.False(value.TryGetProperty("points", out _));
    }

    [Fact]
    public void Parse_SameNameInDistinctObjectsAndNamespaces_KeepsEachValue()
    {
        // Arrange
        const string body = """{"schemas":["urn:example:X","urn:example:Entry"],"name":"core","urn:example:X":"""
            + """{"NAME":"ext"},"addresses":[{"line":"1","primary":true},{"line":"2","primary":false}]}""";

        // Act
        var value = Parse(body)
            .WritableAttributes;

        // Assert
        Assert.Equal(
            "core",
            value
                .GetProperty("name")
                .GetString());

        Assert.Equal(
            "ext",
            value
                .GetProperty("urn:example:X")
                .GetProperty("name")
                .GetString());
    }

    [Fact]
    public void Parse_UnknownContentBeyondTheDepthLimit_ThrowsWithoutAScimType()
    {
        // Arrange
        var body = """{"schemas":["urn:example:Entry"],"name":"A","ignored":[{}]}"""u8.ToArray();

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, s_type, maxDepth: 2));

        // Assert
        Assert.Null(
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Fact]
    public void Parse_UnknownContentWithinTheDepthLimit_DoesNotThrow()
    {
        // Arrange
        var body = """{"schemas":["urn:example:Entry"],"name":"A","ignored":[{}]}"""u8.ToArray();

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, s_type, maxDepth: 3));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Parse_NestedWriteOnlyFields_KeepTheirArrayElementIdentity()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
            "Enrollment",
            "/Enrollments",
            new ScimSchemaDefinition(
                "urn:example:Enrollment",
                null,
                [
                    new ScimAttributeDefinition(
                        "items",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "code",
                                ScimAttributeType.Text,
                                mutability: ScimMutability.WriteOnly),
                        ]),
                ]));

        var body = ("""{"schemas":["urn:example:Enrollment"],"items":[{"label":"A","code":"first"},"""u8
            + """{"label":"B","Code":"second"}]}"""u8).ToArray();

        // Act
        var input = ScimResourceInputValidator.Parse(body, type);

        // Assert
        Assert.Equal(
            ["/items/0/code", "/items/1/code"],
            Array.ConvertAll(
                input
                    .GetWriteOnlyValues()

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                secret => secret.Path));

        Assert.False(
            input
                .WritableAttributes
                .GetProperty("items")[1]
                .TryGetProperty("code", out _));
    }

    [Fact]
    public void Parse_InvalidJsonCarryingASecret_ThrowsInvalidSyntaxWithoutEchoingTheSecret()
    {
        // Arrange
        const string body = """{"pin":"credential-test-only",}""";

        // Act
        var failure = Record.Exception(() => Parse(body));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal("invalidSyntax", error.ScimType);
        Assert.DoesNotContain("credential-test-only", error.ToString(), StringComparison.Ordinal);
    }

    private static ScimResourceInput Parse(
        string body
    ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), s_type);

    [Theory]
    [InlineData("""{"meta":{"version":"1","VERSION":"2"}""")]
    [InlineData("""{"META":{"location":"a","Location":"b","resourceType":"x"}""")]
    [InlineData("""{"groups":[{"value":"1","VALUE":"2"}]""")]
    public void Parse_ReadOnlyValueWithAMemberInTwoSpellings_IgnoresTheValue(
        string start
    )
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            start + ""","schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada"}""");

        // Act
        var input = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            ["schemas", "userName"],
            input
                .WritableAttributes
                .EnumerateObject()
                .Select(member => member.Name)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }
}
