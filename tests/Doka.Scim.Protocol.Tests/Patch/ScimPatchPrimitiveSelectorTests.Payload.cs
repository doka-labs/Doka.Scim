namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchPrimitiveSelectorTests
{
    private const string AssignmentDetail = "The operation contains an invalid or ambiguous assignment.";
    private const string MutabilityDetail = "The operation cannot modify the selected attribute.";
    private const string OnlyRepeatedLabel = """{"schemas":["urn:example:item"],"labels":["a","a"],"title":"kept"}""";
    private const string TwoNeeded = """{"schemas":["urn:example:strict"],"needed":["n","m"]}""";

    [Theory]
    [InlineData("add", TwoLabels)]
    [InlineData("replace", TwoLabels)]
    [InlineData("add", NoLabels)]
    [InlineData("replace", NoLabels)]
    public void Apply_AssignmentToASelectionWithoutAMatch_ThrowsNoTarget(
        string op,
        string resource
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"none\"]","value":"z"}""";

        // Act
        var error = RecordRejection(resource, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal(NoTargetDetail, failure.Message);
    }

    [Theory]
    [InlineData(TwoLabels)]
    [InlineData(NoLabels)]
    public void Apply_RemovalOfASelectionWithoutAMatch_LeavesTheResourceUnchanged(
        string resource
    )
    {
        // Arrange
        const string operation = """{"op":"remove","path":"labels[value eq \"none\"]"}""";

        // Act
        var result = Apply(resource, operation);

        // Assert
        Assert.Equal(resource, result.Resource.GetRawText());
        Assert.False(result.Changed);
    }

    [Theory]
    [InlineData("add", "")]
    [InlineData("replace", "")]
    [InlineData("add", ""","value":{"value":"z"}""")]
    [InlineData("replace", ""","value":{"value":"z"}""")]
    [InlineData("add", ""","value":{}""")]
    [InlineData("add", ""","value":[]""")]
    [InlineData("replace", ""","value":[]""")]
    [InlineData("add", ""","value":["z"]""")]
    [InlineData("replace", ""","value":["z","y"]""")]
    [InlineData("add", ""","value":3""")]
    [InlineData("replace", ""","value":true""")]
    public void Apply_AssignmentToASelectedValueWithoutAScalarOfTheElementType_ThrowsInvalidValue(
        string op,
        string value
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"a\"]"{{value}}}""";

        // Act
        var error = RecordRejection(RepeatedLabels, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (failure.Status, failure.ScimType));
        Assert.Equal(AssignmentDetail, failure.Message);
    }

    [Theory]
    [InlineData("counts", "0", "\"1\"")]
    [InlineData("counts", "0", "1.5")]
    [InlineData("flags", "false", "\"true\"")]
    [InlineData("flags", "false", "0")]
    public void Apply_AssignmentOfAScalarOfAnotherTypeToASelectedValue_ThrowsInvalidValue(
        string list,
        string selected,
        string value
    )
    {
        // Arrange
        var operation = $$"""{"op":"replace","path":"{{list}}[value eq {{selected}}]","value":{{value}}}""";

        // Act
        var error = RecordRejection(FalseAndZero, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (failure.Status, failure.ScimType));
        Assert.Equal(AssignmentDetail, failure.Message);
    }

    [Theory]
    [InlineData("counts", "0", "7", "[7,1,7]")]
    [InlineData("flags", "false", "true", "[true,true,true]")]
    public void Apply_AssignmentOfAScalarOfTheElementTypeToASelectedValue_SetsEveryOccurrence(
        string list,
        string selected,
        string value,
        string expected
    )
    {
        // Arrange
        var operation = $$"""{"op":"replace","path":"{{list}}[value eq {{selected}}]","value":{{value}}}""";

        // Act
        var result = Apply(FalseAndZero, operation);

        // Assert
        Assert.Equal(
            expected,
            result
                .Resource
                .GetProperty(list)
                .GetRawText());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_NullAssignmentToASelectionWithoutAMatch_ThrowsNoTarget(
        string op
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"none\"]","value":null}""";

        // Act
        var error = RecordRejection(TwoLabels, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal(NoTargetDetail, failure.Message);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_NullAssignmentToASelectedValue_RemovesItAndStoresNoNull(
        string op
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"b\"]","value":null}""";

        // Act
        var result = Apply(RepeatedLabels, operation);

        // Assert
        Assert.Equal(
            """["a","a","c"]""",
            result
                .Resource
                .GetProperty("labels")
                .GetRawText());
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"labels[value eq \"a\"]"}""")]
    [InlineData("""{"op":"replace","path":"labels[value eq \"a\"]","value":null}""")]
    [InlineData("""{"op":"add","path":"labels[value pr]","value":null}""")]
    public void Apply_RemovalOfEveryStoredValue_LeavesTheListUnassigned(
        string operation
    )
    {
        // Act
        var result = Apply(OnlyRepeatedLabel, operation);

        // Assert
        Assert.Equal("""{"schemas":["urn:example:item"],"title":"kept"}""", result.Resource.GetRawText());
        Assert.True(result.Changed);
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"needed[value pr]"}""")]
    [InlineData("""{"op":"replace","path":"needed[value pr]","value":null}""")]
    public void Apply_RemovalOfEveryValueOfARequiredList_ThrowsMutability(
        string operation
    )
    {
        // Act
        var error = RecordRejection(TwoNeeded, operation, s_strict);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (failure.Status, failure.ScimType));
        Assert.Equal(MutabilityDetail, failure.Message);
    }

    [Fact]
    public void Apply_RemovalOfOneValueOfARequiredListHoldingTwo_KeepsTheOther()
    {
        // Arrange
        const string operation = """{"op":"remove","path":"needed[value eq \"n\"]"}""";

        // Act
        var result = Apply(TwoNeeded, operation, s_strict);

        // Assert
        Assert.Equal(["m"], Texts(result.Resource, "needed"));
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"schemas[value eq \"urn:example:item\"]"}""", "mutability", MutabilityDetail)]
    [InlineData(
        """{"op":"replace","path":"schemas[value eq \"urn:example:item\"]","value":null}""",
        "mutability",
        MutabilityDetail)]
    [InlineData(
        """{"op":"replace","path":"schemas[value eq \"urn:example:item\"]","value":"urn:example:other"}""",
        "invalidValue",
        "The resource does not satisfy its schema.")]
    [InlineData(
        """{"op":"add","path":"schemas[value eq \"urn:example:item\"]","value":"urn:example:other"}""",
        "invalidValue",
        "The resource does not satisfy its schema.")]
    public void Apply_SelectedChangeOfTheDeclaredBaseSchema_IsRejected(
        string operation,
        string scimType,
        string detail
    )
    {
        // Act
        var error = RecordRejection(TwoLabels, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, scimType), (failure.Status, failure.ScimType));
        Assert.Equal(detail, failure.Message);
    }

    [Fact]
    public void Apply_SelectedAssignmentOfTheDeclaredBaseSchemaToItself_ReportsNoChange()
    {
        // Arrange
        const string operation =
            """{"op":"replace","path":"schemas[value eq \"urn:example:item\"]","value":"urn:example:item"}""";

        // Act
        var result = Apply(TwoLabels, operation);

        // Assert
        Assert.Equal(TwoLabels, result.Resource.GetRawText());
        Assert.False(result.Changed);
    }
}
