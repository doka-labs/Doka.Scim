using System.Linq;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    [Fact]
    public void Apply_EarlierOperationCreatesTheRecordALaterFilteredAddSelects_AddsTheChildToTheCreatedRecord()
    {
        // Arrange
        const string operations = """
            {"op":"add","path":"emails","value":[{"type":"other"}]},
            {"op":"add","path":"emails[type eq \"other\"].value","value":"c"}
            """;

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operations);

        // Assert
        Assert.Equal(
            ["type=\"work\";value=\"a\"", "type=\"home\";value=\"b\"", "type=\"other\";value=\"c\""],
            EmailTypesAndValues(result.Resource));
    }

    [Fact]
    public void Apply_FilteredAddBeforeTheOperationCreatingItsRecord_ThrowsNoTargetAndKeepsTheOriginal()
    {
        // Arrange
        var original = Element(User);
        var before = original.GetRawText();
        var operations = Parse(
            ScimIdentityResourceTypes.User,
            """
            {"op":"replace","path":"active","value":false},
            {"op":"add","path":"emails[type eq \"other\"].value","value":"c"},
            {"op":"add","path":"emails","value":[{"type":"other"}]}
            """);

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            original,
            ScimIdentityResourceTypes.User,
            operations,
            new ScimFilterEvaluator()));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal("No current value matches the PATCH selector.", failure.Message);
        Assert.Equal(before, original.GetRawText());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_RecordEditedOutOfItsOwnSelection_KeepsTheChange(
        string op
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"emails[type eq \"home\"].type","value":"other"}""";

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        Assert.Equal(["type=\"work\";value=\"a\"", "type=\"other\";value=\"b\""], EmailTypesAndValues(result.Resource));
    }

    [Fact]
    public void Apply_RemovalRepeatingASelectionItsRecordWasEditedOutOf_KeepsTheEditedRecord()
    {
        // Arrange
        const string operations = """
            {"op":"add","path":"emails[type eq \"home\"].type","value":"other"},
            {"op":"remove","path":"emails[type eq \"home\"]"}
            """;

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operations);

        // Assert
        Assert.Equal(["type=\"work\";value=\"a\"", "type=\"other\";value=\"b\""], EmailTypesAndValues(result.Resource));
    }

    private static string[] EmailTypesAndValues(
        JsonElement resource
    ) => resource
        .GetProperty("emails")
        .EnumerateArray()
        .Select(email => "type=" + Raw(email, "type") + ";value=" + Raw(email, "value"))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string Raw(
        JsonElement record,
        string member
    ) => record
        .GetProperty(member)
        .GetRawText();
}
