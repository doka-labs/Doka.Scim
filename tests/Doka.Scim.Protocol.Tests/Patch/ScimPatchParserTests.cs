using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchParserTests
{
    private const string Companion = "urn:example:messages:trace";

    private const string ReplaceSelectedLabelWithScalar =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"labels[value eq \"a\"]","value":"b"}]}""";

    private const string ReplaceSelectedLabelWithArray =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"labels[value eq \"a\"]","value":["b"]}]}""";

    private static readonly ScimResourceTypeDefinition s_labeled = new(
        "Item",
        "/Items",
        new ScimSchemaDefinition(
            "urn:example:item",
            "Item",
            [new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true)]));

    [Theory]
    [InlineData(ScimMessageUris.PatchOp)]
    [InlineData("relative/path")]
    [InlineData("urn:example:\u00e4")]
    [InlineData("")]
    public void Parse_SchemaListWithARepeatedOrInvalidEntry_ThrowsInvalidSyntax(
        string extra
    )
    {
        // Arrange
        var input = RemoveTitle(ScimMessageUris.PatchOp, extra);

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(input, ScimIdentityResourceTypes.User));

        // Assert
        var direct = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, direct.Status);
        Assert.Equal("invalidSyntax", direct.ScimType);
    }

    [Theory]
    [InlineData(ScimMessageUris.PatchOp)]
    [InlineData("relative/path")]
    [InlineData("urn:example:\u00e4")]
    [InlineData("")]
    public void ParseElement_SchemaListWithARepeatedOrInvalidEntry_ThrowsInvalidSyntax(
        string extra
    )
    {
        // Arrange
        var body = Element(RemoveTitle(ScimMessageUris.PatchOp, extra));

        // Act
        var error = Record.Exception(() => ScimPatchParser.ParseElement(body, ScimIdentityResourceTypes.User));

        // Assert
        var embedded = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, embedded.Status);
        Assert.Equal("invalidSyntax", embedded.ScimType);
    }

    [Theory]
    [InlineData(ScimMessageUris.PatchOp, Companion)]
    [InlineData(Companion, ScimMessageUris.PatchOp)]
    public void Parse_PatchSchemaWithOneCompanionInEitherOrder_ReturnsTheOperation(
        string first,
        string second
    )
    {
        // Arrange
        var input = RemoveTitle(first, second);

        // Act
        var parsed = ScimPatchParser.Parse(input, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Single(parsed);
    }

    [Theory]
    [InlineData(ScimMessageUris.PatchOp, Companion)]
    [InlineData(Companion, ScimMessageUris.PatchOp)]
    public void Parse_CompanionSchemaListedTwice_ThrowsInvalidSyntax(
        string first,
        string second
    )
    {
        // Arrange
        var invalid = RemoveTitle(first, second, Companion);

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(invalid, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidSyntax", rejection.ScimType);
    }

    [Theory]
    [InlineData(1, 4, 1024, "members[(value pr)]", "open groups or value paths (maximum 1)")]
    [InlineData(4, 1, 1024, "members[value pr or display pr]", "atomic conditions (maximum 1)")]
    [InlineData(4, 4, 6, "members", "UTF-8 bytes (maximum 6)")]
    public void Parse_PathAboveAFilterLimit_ThrowsBadRequestNamingTheLimitWithoutThePath(
        int depth,
        int conditions,
        int bytes,
        string path,
        string detail
    )
    {
        // Arrange
        var input = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "remove",
                        path,
                    },
                },
            });

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(
            input,
            ScimIdentityResourceTypes.Group,
            limits: new ScimFilterLimits(depth, conditions, bytes)));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Null(rejection.ScimType);
        Assert.Contains(detail, rejection.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("members", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseElement_RemoveWithoutAPath_ThrowsNoTarget()
    {
        // Arrange
        const string operation = """{"op":"remove"}""";

        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("noTarget", rejection.ScimType);
    }

    [Theory]
    [InlineData("""{"op":"add"}""")]
    [InlineData("""{"op":"add","path":"displayName"}""")]
    [InlineData("""{"op":"replace","path":"displayName"}""")]
    [InlineData("""{"op":"replace","value":{}}""")]
    [InlineData("""{"op":"replace","value":[]}""")]
    public void ParseElement_AddOrReplaceWithoutAUsableValue_ThrowsInvalidValue(
        string operation
    )
    {
        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Theory]
    [InlineData("""{"op":"REPLACE ","path":"displayName","value":"X"}""")]
    [InlineData("""{"op":"move","path":"displayName"}""")]
    public void ParseElement_UnknownOperationName_ThrowsInvalidSyntax(
        string operation
    )
    {
        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidSyntax", rejection.ScimType);
    }

    [Fact]
    public void ParseElement_OperationNameRepeatedInAnotherCase_ThrowsWithoutScimType()
    {
        // Arrange
        const string operation = """{"op":"add","Op":"remove","value":{}}""";

        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(rejection.ScimType);
    }

    [Fact]
    public void ParseElement_RemoveWithANullPath_ThrowsNoTarget()
    {
        // Arrange
        const string operation = """{"op":"remove","path":null}""";

        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("noTarget", rejection.ScimType);
    }

    [Fact]
    public void ParseElement_RemoveWithAStringPath_ReturnsTheRemoval()
    {
        // Arrange
        const string operation = """{"op":"remove","path":"nickName"}""";

        // Act
        var operations = Parse(operation, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            ScimPatchAction.Remove,
            Assert.Single(operations)
                .Action);
    }

    [Fact]
    public void Parse_TruncatedDocumentAboveTheOperationLimit_ThrowsBeforeReadingTheExcessOperation()
    {
        // Arrange
        var truncated = """{"Operations":[{},{"unread":"""u8.ToArray();

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(
            truncated,
            ScimIdentityResourceTypes.Group,
            maximumOperations: 1));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(rejection.ScimType);
        Assert.Contains("operation count", rejection.Message);
    }

    [Fact]
    public void Parse_DocumentStartingWithAByteOrderMark_ReturnsTheOperation()
    {
        // Arrange
        var bytes = RemoveMembersWithByteOrderMark();

        // Act
        var parsed = ScimPatchParser.Parse(bytes, ScimIdentityResourceTypes.Group);

        // Assert
        Assert.Equal(
            ScimPatchAction.Remove,
            Assert.Single(parsed)
                .Action);
    }

    [Fact]
    public void Parse_DocumentDeeperThanTheJsonDepthLimit_ThrowsWithoutScimType()
    {
        // Arrange
        var bytes = RemoveMembersWithByteOrderMark();

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(
            bytes,
            ScimIdentityResourceTypes.Group,
            maximumJsonDepth: 2));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(rejection.ScimType);
    }

    [Fact]
    public void Parse_PrimitiveSelectorWithAScalarValue_AssignsTheValue()
    {
        // Arrange
        var valid = Encoding.UTF8.GetBytes(ReplaceSelectedLabelWithScalar);

        // Act
        var parsed = ScimPatchParser.Parse(valid, s_labeled);

        // Assert
        Assert.Equal(
            "b",
            parsed[0]
                .Assignments[0]
                .Value
                .GetString());
    }

    [Fact]
    public void Parse_PrimitiveSelectorWithAnArrayValue_ThrowsInvalidValue()
    {
        // Arrange
        var invalid = Encoding.UTF8.GetBytes(ReplaceSelectedLabelWithArray);

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(invalid, s_labeled));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    private static byte[] RemoveTitle(
        params string[] schemas
    ) => JsonSerializer.SerializeToUtf8Bytes(
        new
        {
            schemas,
            Operations = new[]
            {
                new
                {
                    op = "remove",
                    path = "title",
                },
            },
        });

    private static byte[] RemoveMembersWithByteOrderMark() =>
    [
        .. Encoding.UTF8.Preamble,
        .. """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
        + """{"op":"remove","path":"members"}]}"""u8,
    ];

    private static JsonElement Element(
        byte[] json
    )
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static ImmutableArray<ScimPatchOperation> Parse(
        string operations,
        ScimResourceTypeDefinition type,
        ScimCompatibilityProfile profile = ScimCompatibilityProfile.Default
    )
    {
        using var doc = JsonDocument.Parse(
            $$"""{"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[{{operations}}]}""");

        return ScimPatchParser.ParseElement(doc.RootElement, type, profile);
    }
}
