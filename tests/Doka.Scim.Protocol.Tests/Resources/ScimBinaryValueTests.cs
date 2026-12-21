using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimBinaryValueTests
{
    [Theory]
    [InlineData(ScimBinaryEncoding.Base64, false, "+/8")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "-_8")]
    [InlineData(ScimBinaryEncoding.Base64Url, true, "-_8=")]
    [InlineData(ScimBinaryEncoding.Base64Url, true, "-___")]
    public void Bind_TextInTheDeclaredAlphabetAndPadding_MatchesTheParsedInput(
        ScimBinaryEncoding encoding,
        bool requirePadding,
        string text
    )
    {
        // Arrange
        var type = TypeFor(encoding, requirePadding);
        var filter = Filter($"payload eq \"{text}\"");
        var input = ScimResourceInputValidator.Parse(Payload(type, text), type);

        // Act
        var matches = new ScimFilterEvaluator()
            .Bind(filter, type)(input.WritableAttributes);

        // Assert
        Assert.True(matches);
    }

    [Theory]
    [InlineData(ScimBinaryEncoding.Base64, true, "+/8")]
    [InlineData(ScimBinaryEncoding.Base64, false, "-_8=")]
    [InlineData(ScimBinaryEncoding.Base64Url, true, "-_8")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "-/8=")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "+/8=")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "A")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "-_8==")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "-_ 8")]
    public void Parse_TextOutsideTheDeclaredAlphabetOrPadding_ThrowsInvalidValue(
        ScimBinaryEncoding encoding,
        bool requirePadding,
        string text
    )
    {
        // Arrange
        var type = TypeFor(encoding, requirePadding);
        var bytes = Payload(type, text);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(bytes, type));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [InlineData(ScimBinaryEncoding.Base64, true, "+/8")]
    [InlineData(ScimBinaryEncoding.Base64, false, "-_8=")]
    [InlineData(ScimBinaryEncoding.Base64Url, true, "-_8")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "-/8=")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "+/8=")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "A")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "-_8==")]
    [InlineData(ScimBinaryEncoding.Base64Url, false, "-_ 8")]
    public void Bind_TextOutsideTheDeclaredAlphabetOrPadding_ThrowsInvalidFilter(
        ScimBinaryEncoding encoding,
        bool requirePadding,
        string text
    )
    {
        // Arrange
        var type = TypeFor(encoding, requirePadding);
        var filter = Filter($"payload eq \"{text}\"");
        var evaluator = new ScimFilterEvaluator();

        // Act
        var error = Record.Exception(() => evaluator.Bind(filter, type));

        // Assert
        Assert.Equal(
            "invalidFilter",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [InlineData(ScimBinaryEncoding.Base64, "/x")]
    [InlineData(ScimBinaryEncoding.Base64Url, "_x")]
    [InlineData(ScimBinaryEncoding.Base64Url, "-_9=")]
    public void TryDecode_SpellingWithUnusedPadBits_ReturnsTrue(
        ScimBinaryEncoding encoding,
        string spelling
    )
    {
        // Arrange
        var field = new ScimAttributeDefinition("data", ScimAttributeType.Binary) { BinaryEncoding = encoding };

        // Act
        var decoded = ScimBinaryValue.TryDecode(field, spelling, out _);

        // Assert
        Assert.True(decoded);
    }

    [Theory]
    [InlineData(ScimBinaryEncoding.Base64, "/x", "/w==")]
    [InlineData(ScimBinaryEncoding.Base64Url, "_x", "_w")]
    [InlineData(ScimBinaryEncoding.Base64Url, "-_9=", "-_8")]
    public void Encode_OctetsOfASpellingWithUnusedPadBits_ReturnsTheCanonicalSpelling(
        ScimBinaryEncoding encoding,
        string spelling,
        string canonical
    )
    {
        // Arrange
        var field = new ScimAttributeDefinition("data", ScimAttributeType.Binary) { BinaryEncoding = encoding };
        if (!ScimBinaryValue.TryDecode(field, spelling, out var bytes))
        {
            throw new InvalidOperationException("The spelling does not decode.");
        }

        // Act
        var text = ScimBinaryValue.Encode(field, bytes);

        // Assert
        Assert.Equal(canonical, text);
    }

    [Fact]
    public void Apply_ReplacementSpellingTheImmutableOctetsWithPadding_KeepsTheStoredSpelling()
    {
        // Arrange
        var type = TypeFor(ScimBinaryEncoding.Base64Url, false);
        var old = StoredPayload(type);
        var proposed = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:example:binary"],"payload":"-_8="}"""u8.ToArray(),
            type);

        // Act
        var replaced = ScimReplacement.Apply(old, type, proposed);

        // Assert
        Assert.Equal(
            "-_8",
            replaced
                .WritableAttributes
                .GetProperty("payload")
                .GetString());
    }

    [Fact]
    public void Apply_PatchSpellingTheImmutableOctetsWithPadding_ReportsNoChange()
    {
        // Arrange
        var type = TypeFor(ScimBinaryEncoding.Base64Url, false);
        var old = StoredPayload(type);
        var operations = ScimPatchParser.Parse(
            ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
                + """{"op":"replace","path":"payload","value":"-_8="}]}"""u8).ToArray(),
            type);

        // Act
        var result = ScimPatchApplicator.Apply(old, type, operations, new ScimFilterEvaluator());

        // Assert
        Assert.False(result.Changed);
    }

    [Fact]
    public void Bind_EndsWithFilterSpellingAByteSuffix_MatchesTheDecodedOctets()
    {
        // Arrange
        var type = TypeFor(ScimBinaryEncoding.Base64Url, false);
        var old = StoredPayload(type);
        var filter = Filter("payload ew \"_w==\"");

        // Act
        var matches = new ScimFilterEvaluator()
            .Bind(filter, type)(old);

        // Assert
        Assert.True(matches);
    }

    [Fact]
    public void BinaryEncoding_SetOnATextAttribute_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(()
            => new ScimAttributeDefinition("name", ScimAttributeType.Text)
            {
                BinaryEncoding = ScimBinaryEncoding.Base64Url,
            });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void RequiresBinaryPadding_SetOnATextAttribute_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(()
            => new ScimAttributeDefinition("name", ScimAttributeType.Text) { RequiresBinaryPadding = true });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void BinaryEncoding_UndefinedValueOnABinaryAttribute_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(()
            => new ScimAttributeDefinition("data", ScimAttributeType.Binary)
            {
                BinaryEncoding = (ScimBinaryEncoding)99,
            });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void TryGetSubAttribute_ValueOfTheUserCertificates_DeclaresTheStandardAlphabet()
    {
        // Arrange
        var certificates = UserCertificates();

        // Act
        var found = certificates.TryGetSubAttribute("value", out var value);

        // Assert
        Assert.True(found);
        Assert.Equal(
            ScimBinaryEncoding.Base64,
            Assert.IsType<ScimAttributeDefinition>(value, exactMatch: false)
                .BinaryEncoding);
    }

    [Fact]
    public void TryDecode_UrlAlphabetTextForTheUserCertificateValue_ReturnsFalse()
    {
        // Arrange
        if (!UserCertificates()
            .TryGetSubAttribute("value", out var value))
        {
            throw new InvalidOperationException("The certificate list declares no value.");
        }

        // Act
        var decoded = ScimBinaryValue.TryDecode(value, "-_8=", out _);

        // Assert
        Assert.False(decoded);
    }

    private static ScimAttributeDefinition UserCertificates()
        => ScimIdentitySchemas.User.TryGetAttribute("x509Certificates", out var certificates)
            ? certificates
            : throw new InvalidOperationException("The user schema declares no certificates.");

    private static ScimFilter Filter(
        string text
    ) => ScimFilterParser.TryParse(text, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The filter does not parse.");

    private static byte[] Payload(
        ScimResourceTypeDefinition type,
        string text
    ) => JsonSerializer.SerializeToUtf8Bytes(
        new
        {
            schemas = new[] { type.BaseSchema.Id },
            payload = text,
        });

    private static JsonElement StoredPayload(
        ScimResourceTypeDefinition type
    ) => JsonSerializer.SerializeToElement(
        new
        {
            schemas = new[] { type.BaseSchema.Id },
            payload = "-_8",
        });

    private static ScimResourceTypeDefinition TypeFor(
        ScimBinaryEncoding encoding,
        bool requirePadding
    ) => new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:binary",
            "Entry",
            [
                new ScimAttributeDefinition("payload", ScimAttributeType.Binary, mutability: ScimMutability.Immutable)
                {
                    BinaryEncoding = encoding,
                    RequiresBinaryPadding = requirePadding,
                },
            ]));
}
