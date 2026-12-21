using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimServerValueTests
{
    private const string SubmittedBadge =
        """{"schemas":["urn:example:badge"],"entries":[{"name":"a","value":"forged"},{"name":"b"}],"seal":"""
        + """{"flags":22}}""";

    private const string OldEntry =
        """{"schemas":["urn:example:badge"],"entries":[{"name":"old","type":"present","value":"old"}]}""";

    private static readonly ScimResourceTypeDefinition s_type = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition(
                    "entries",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("name", ScimAttributeType.Text, required: true),
                        new ScimAttributeDefinition(
                            "mark",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition(
                            "type",
                            ScimAttributeType.Text,
                            required: true,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition(
                            "value",
                            ScimAttributeType.Text,
                            required: true,
                            mutability: ScimMutability.ReadOnly),
                    ]),
                new ScimAttributeDefinition(
                    "seal",
                    ScimAttributeType.Complex,
                    mutability: ScimMutability.ReadOnly,
                    subAttributes:
                    [
                        new ScimAttributeDefinition(
                            "privateCode",
                            ScimAttributeType.Text,
                            required: true,
                            mutability: ScimMutability.ReadOnly,
                            returned: ScimReturned.Never),
                        new ScimAttributeDefinition("flags", ScimAttributeType.Boolean, multiValued: true),
                    ]),
            ]));

    private static readonly ScimFilterEvaluator s_evaluator = new();

    [Fact]
    public void NeedsServerValues_SubmittedInputWithoutServerComponents_ReturnsTrue()
    {
        // Arrange
        var input = Submitted(SubmittedBadge);

        // Act
        var needed = ScimResourceInputValidator.NeedsServerValues(s_type, input, _ => false);

        // Assert
        Assert.True(needed);
    }

    [Fact]
    public void
        ApplyProtectedServerValues_AuthoritativeComponents_ReplaceClientValuesAndKeepTheGeneratedSecretSeparate()
    {
        // Arrange
        var input = Submitted(SubmittedBadge);
        var settings = Settings();

        // Act
        var generated = ScimResourceInputValidator.ApplyProtectedServerValues(
            s_type,
            input,
            settings,
            _ => false,
            s_evaluator);

        // Assert
        var secret = Assert.Single(generated.GetWriteOnlyValues());
        Assert.Equal("/seal/privateCode", secret.Path);
        Assert.Equal(
            "private-fixture",
            secret
                .GetValue()
                .GetString());

        Assert.DoesNotContain("private-fixture", generated.WritableAttributes.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(
            "second",
            generated
                .WritableAttributes
                .GetProperty("entries")[1]
                .GetProperty("type")
                .GetString());

        Assert.False(input.TryGetProperty("seal", out _));
    }

    [Fact]
    public void NeedsServerValues_GeneratedResourceWithItsSealedSecret_ReturnsFalse()
    {
        // Arrange
        var generated = Generated();
        var secretPath = SecretPath(generated);

        // Act
        var needed = ScimResourceInputValidator.NeedsServerValues(
            s_type,
            generated.WritableAttributes,
            path => path == secretPath);

        // Assert
        Assert.False(needed);
    }

    [Fact]
    public void ValidateServerValues_GeneratedResourceWithItsSealedSecret_DoesNotThrow()
    {
        // Arrange
        var generated = Generated();
        var secretPath = SecretPath(generated);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.ValidateServerValues(
            s_type,
            generated.WritableAttributes,
            path => path == secretPath,
            s_evaluator));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Bind_PathOfAGeneratedSecret_ThrowsScimProtocolException()
    {
        // Arrange
        var secretPath = SecretPath(Generated());

        // Act
        var error = Record.Exception(() => ScimPrivateFieldPath.Bind(s_type, secretPath));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void BindStored_PathOfAGeneratedSecret_ReturnsItsAttributePath()
    {
        // Arrange
        var secretPath = SecretPath(Generated());

        // Act
        var bound = ScimPrivateFieldPath.BindStored(s_type, secretPath);

        // Assert
        Assert.Equal("seal.privateCode", bound.AttributePath);
    }

    [Fact]
    public void ApplyProtectedServerValues_AuthoritativeComponentsRepeatingAListIdentity_ThrowsServiceUnavailable()
    {
        // Arrange
        var input = Submitted(SubmittedBadge);
        var settings = Settings();
        settings["/entries/1/type"] = settings["/entries/0/type"];

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.ApplyProtectedServerValues(
            s_type,
            input,
            settings,
            _ => false,
            s_evaluator));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.False(input.TryGetProperty("seal", out _));
    }

    [Theory]
    [InlineData("/entries/0/name", "\"forbidden\"")]
    [InlineData("/seal", "{\"privateCode\":\"fixture\",\"wrong\":4}")]
    [InlineData("/seal", "{\"flags\":[1],\"privateCode\":\"fixture\"}")]
    [InlineData("/seal", "{\"flags\":[true]}")]
    [InlineData("/entries/00/type", "\"wrong\"")]
    [InlineData("/id", "\"forbidden\"")]
    public void ApplyProtectedServerValues_InvalidProviderAssignment_ThrowsServiceUnavailableWithoutEchoingTheValue(
        string location,
        string raw
    )
    {
        // Arrange
        var input = Element(
            """{"schemas":["urn:example:badge"],"entries":[{"name":"a","type":"valid","value":"retained"}]}""");

        ScimResourceInputValidator.ValidateServerValues(s_type, input, _ => false, s_evaluator);
        var assignments = new Dictionary<string, JsonElement> { [location] = Element(raw) };

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.ApplyProtectedServerValues(
            s_type,
            input,
            assignments,
            _ => false,
            s_evaluator));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, failure.Status);
        Assert.DoesNotContain("fixture", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyProtectedServerValues_FillMissingOnly_PreservesValuesAndSealedPresenceAtTheCurrentOwner()
    {
        // Arrange
        var before = Element(
            """{"schemas":["urn:example:badge"],"entries":[{"name":"old","type":"present","value":"old"},"""
            + """{"name":"new"}],"seal":{"flags":[true]}}""");

        var assignments = new Dictionary<string, JsonElement>
        {
            ["/entries/0/type"] = JsonSerializer.SerializeToElement("replacement"),
            ["/entries/1/type"] = JsonSerializer.SerializeToElement("new"),
            ["/entries/1/value"] = JsonSerializer.SerializeToElement("supplied"),
            ["/seal/privateCode"] = JsonSerializer.SerializeToElement("replacement"),
        };

        // Act
        var result = ScimResourceInputValidator.ApplyProtectedServerValues(
            s_type,
            before,
            assignments,
            path => path == "/seal/privateCode",
            s_evaluator,
            fillMissingOnly: true);

        // Assert
        Assert.Empty(result.GetWriteOnlyValues());
        Assert.Equal(
            "present",
            result
                .WritableAttributes
                .GetProperty("entries")[0]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "supplied",
            result
                .WritableAttributes
                .GetProperty("entries")[1]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewServerValuePaths_ReplacementPlacingANewOwnerBeforeTheOldOne_ListsOnlyTheNewOwner(
        bool usePatch
    )
    {
        // Arrange
        var before = Element(OldEntry);
        var next = NewOwnerBeforeOld(before, usePatch, out var patch);

        // Act
        var paths = ScimResourceInputValidator.NewServerValuePaths(s_type, before, next, patch, s_evaluator);

        // Assert
        Assert.Contains("/entries/0/mark", paths);
        Assert.DoesNotContain("/entries/1/mark", paths);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ApplyProtectedServerValues_OptionalAssignmentsWithNewOwnerPaths_AreConfinedToTheNewListOwner(
        bool usePatch
    )
    {
        // Arrange
        var before = Element(OldEntry);
        var next = NewOwnerBeforeOld(before, usePatch, out var patch);
        var paths = ScimResourceInputValidator.NewServerValuePaths(s_type, before, next, patch, s_evaluator);
        var provided = new Dictionary<string, JsonElement>
        {
            ["/entries/0/mark"] = Element("\"generated\""),
            ["/entries/1/mark"] = Element("\"surplus\""),
            ["/entries/0/type"] = Element("\"new\""),
            ["/entries/0/value"] = Element("\"next\""),
        };

        // Act
        var result = ScimResourceInputValidator.ApplyProtectedServerValues(
            s_type,
            next,
            provided,
            _ => false,
            s_evaluator,
            fillMissingOnly: true,
            newOwnerPaths: paths);

        // Assert
        var entries = result.WritableAttributes.GetProperty("entries");
        Assert.Equal(
            "generated",
            entries[0]
                .GetProperty("mark")
                .GetString());

        Assert.False(
            entries[1]
                .TryGetProperty("mark", out _));
    }

    private static Dictionary<string, JsonElement> Settings() => new()
    {
        ["/entries/0/type"] = JsonSerializer.SerializeToElement("first"),
        ["/entries/1/type"] = JsonSerializer.SerializeToElement("second"),
        ["/entries/0/value"] = JsonSerializer.SerializeToElement("alpha"),
        ["/entries/1/value"] = JsonSerializer.SerializeToElement("alpha"),
        ["/seal"] = Element("""{"flags":[false,true],"privateCode":"private-fixture"}"""),
    };

    private static ScimResourceInput Generated() => ScimResourceInputValidator.ApplyProtectedServerValues(
        s_type,
        Submitted(SubmittedBadge),
        Settings(),
        _ => false,
        s_evaluator);

    private static string SecretPath(
        ScimResourceInput generated
    ) => generated
        .GetWriteOnlyValues()
        .Single()
        .Path;

    private static JsonElement NewOwnerBeforeOld(
        JsonElement before,
        bool usePatch,
        out ScimPatchResult? patch
    )
    {
        const string add = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"entries","value":[{"name":"new"},{"name":"old"}]}]}""";

        patch = usePatch
            ? ScimPatchApplicator.Apply(
                before,
                s_type,
                ScimPatchParser.Parse(Encoding.UTF8.GetBytes(add), s_type),
                s_evaluator)
            : null;

        return patch?.Resource
            ?? ScimReplacement.Apply(
                    before,
                    s_type,
                    ScimResourceInputValidator.Parse(
                        """{"schemas":["urn:example:badge"],"entries":[{"name":"new"},{"name":"old"}]}"""u8.ToArray(),
                        s_type),
                    s_evaluator)
                .WritableAttributes;
    }

    private static JsonElement Submitted(
        string json
    ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), s_type)
        .WritableAttributes;

    private static JsonElement Element(
        string value
    )
    {
        using var document = JsonDocument.Parse(value);
        return document.RootElement.Clone();
    }
}
