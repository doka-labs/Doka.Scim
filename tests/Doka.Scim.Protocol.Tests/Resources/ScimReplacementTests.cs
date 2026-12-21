using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimReplacementTests
{
    private static readonly ScimResourceTypeDefinition s_type = new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:Entry",
            "Entry",
            [
                new ScimAttributeDefinition("name", ScimAttributeType.Text, required: true),
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition(
                    "serial",
                    ScimAttributeType.Text,
                    mutability: ScimMutability.Immutable,
                    caseExact: true),
                new ScimAttributeDefinition("server", ScimAttributeType.Text, mutability: ScimMutability.ReadOnly),
            ]));

    private static readonly ScimResourceTypeDefinition s_badges = new(
        "BadgeSet",
        "/BadgeSets",
        new ScimSchemaDefinition(
            "urn:example:badges",
            "Badges",
            [
                new ScimAttributeDefinition(
                    "badges",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "serial",
                            ScimAttributeType.Text,
                            caseExact: true,
                            mutability: ScimMutability.Immutable),
                        new ScimAttributeDefinition(
                            "issuer",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    ]),
            ]));

    [Fact]
    public void Apply_FirstValueForAnEmptyImmutableCollection_StoresTheValue()
    {
        // Arrange
        var schema = new ScimSchemaDefinition(
            "urn:example:initial",
            "Initial",
            [
                new ScimAttributeDefinition(
                    "serials",
                    ScimAttributeType.Text,
                    multiValued: true,
                    mutability: ScimMutability.Immutable),
            ]);

        var type = new ScimResourceTypeDefinition("Initial", "/Initials", schema);
        var old = JsonSerializer.SerializeToElement(new { serials = Array.Empty<string>() });
        var proposed = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:example:initial"],"serials":["123"]}"""u8.ToArray(),
            type);

        // Act
        var result = ScimReplacement.Apply(old, type, proposed);

        // Assert
        Assert.Equal(
            "123",
            result
                .WritableAttributes
                .GetProperty("serials")[0]
                .GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(""","stamp":"spoofed" """)]
    public void Apply_UnchangedImmutableObjectWithAnIgnoredServerChild_KeepsTheServerChild(
        string serverInput
    )
    {
        // Arrange
        var schema = new ScimSchemaDefinition(
            "urn:example:sealed",
            "Sealed",
            [
                new ScimAttributeDefinition(
                    "seal",
                    ScimAttributeType.Complex,
                    mutability: ScimMutability.Immutable,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("code", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "stamp",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition("aliases", ScimAttributeType.Text, multiValued: true),
                    ]),
            ]);

        var type = new ScimResourceTypeDefinition("Sealed", "/Seals", schema);
        var old = JsonSerializer.SerializeToElement(
            new
            {
                seal = new
                {
                    code = "X",
                    stamp = "server",
                    aliases = Array.Empty<string>(),
                },
            });

        var input = ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes("""{"schemas":["urn:example:sealed"],"seal":{"code":"X" """ + serverInput + "}}"),
            type);

        // Act
        var result = ScimReplacement.Apply(old, type, input);

        // Assert
        Assert.Equal(
            "server",
            result
                .WritableAttributes
                .GetProperty("seal")
                .GetProperty("stamp")
                .GetString());
    }

    [Fact]
    public void Apply_OmittedMembers_ClearsOptionalWritableButRetainsAssignedImmutableAndServerData()
    {
        // Arrange
        var old = JsonSerializer.SerializeToElement(
            new
            {
                name = "Alpha",
                serial = "abc",
                label = "old",
                server = "known",
            });

        var input = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:example:Entry"],"name":"Beta","server":"spoof"}"""u8.ToArray(),
            s_type);

        // Act
        var desired = ScimReplacement.Apply(old, s_type, input)
            .WritableAttributes;

        // Assert
        Assert.False(desired.TryGetProperty("label", out _));
        Assert.Equal(
            "abc",
            desired
                .GetProperty("serial")
                .GetString());

        Assert.Equal(
            "known",
            desired
                .GetProperty("server")
                .GetString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"ABC\"")]
    public void Apply_AssignedImmutableClearedOrChanged_ThrowsMutability(
        string serial
    )
    {
        // Arrange
        var old = JsonSerializer.SerializeToElement(
            new
            {
                name = "Alpha",
                serial = "abc",
            });

        var input = ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes($$"""{"schemas":["urn:example:Entry"],"name":"Beta","serial":{{serial}}}"""),
            s_type);

        // Act
        var error = Record.Exception(() => ScimReplacement.Apply(old, s_type, input));

        // Assert
        var exception = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", exception.ScimType);
        Assert.Equal(400, exception.Status);
    }

    [Fact]
    public void Apply_OmissionUnderAQualifiedDefault_StoresTheDefault()
    {
        // Arrange
        var policy = LabelDefault();
        var old = AlphaWithOldLabel();
        var omitted = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:example:Entry"],"name":"Beta"}"""u8.ToArray(),
            s_type);

        // Act
        var result = ScimReplacement.Apply(old, s_type, omitted, policy: policy);

        // Assert
        Assert.Equal(
            "new",
            result
                .WritableAttributes
                .GetProperty("label")
                .GetString());
    }

    [Fact]
    public void Apply_ExplicitNullUnderAQualifiedDefault_StillClearsTheValue()
    {
        // Arrange
        var policy = LabelDefault();
        var old = AlphaWithOldLabel();
        var explicitNull = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:example:Entry"],"name":"Beta","label":null}"""u8.ToArray(),
            s_type);

        // Act
        var result = ScimReplacement.Apply(old, s_type, explicitNull, policy: policy);

        // Assert
        Assert.Equal(
            JsonValueKind.Null,
            result.WritableAttributes.GetProperty("label")
                .ValueKind);
    }

    private static ScimPutPolicy LabelDefault() => new(
        s_type,
        "verified-client-v3",
        [new ScimPutRule(s_type.BaseSchema.Id, "label", JsonSerializer.SerializeToElement("new"))]);

    private static JsonElement AlphaWithOldLabel() => JsonSerializer.SerializeToElement(
        new
        {
            name = "Alpha",
            label = "old",
        });

    private static JsonElement Element(
        string json
    )
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
