using System.Text;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchParserTests
{
    private const string PathDetail = "The PATCH path is invalid for this resource type.";
    private const string SelectorDetail = "The PATCH selector is invalid.";

    [Theory]
    [InlineData("add", "labels.value", "invalidPath", PathDetail)]
    [InlineData("replace", "labels.value", "invalidPath", PathDetail)]
    [InlineData("remove", "labels.value", "invalidPath", PathDetail)]
    [InlineData("replace", "labels[value eq \\\"a\\\"].value", "invalidPath", PathDetail)]
    [InlineData("remove", "labels[value eq \\\"a\\\"].value", "invalidPath", PathDetail)]
    [InlineData("replace", "labels[0]", "invalidFilter", SelectorDetail)]
    [InlineData("remove", "labels[0]", "invalidFilter", SelectorDetail)]
    [InlineData("remove", "labels[1].value", "invalidFilter", SelectorDetail)]
    [InlineData("remove", "labels[]", "invalidFilter", SelectorDetail)]
    public void Parse_PathIntoAPrimitiveListThatNamesNoValueSelection_RejectsWithBadRequest(
        string op,
        string path,
        string scimType,
        string detail
    )
    {
        // Arrange
        var value = op == "remove"
            ? ""
            : ""","value":"b" """;

        var input = Encoding.UTF8.GetBytes(
            $$"""{"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":["""
            + $$"""{"op":"{{op}}","path":"{{path}}"{{value}}}]}""");

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(input, s_labeled));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, scimType), (failure.Status, failure.ScimType));
        Assert.Equal(detail, failure.Message);
    }
}
