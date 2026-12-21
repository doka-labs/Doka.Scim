using System.Text.Json;
using Doka.Scim.Protocol.Filters;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchPrimitiveSelectorTests
{
    private const string SelectorSchemaDetail = "The selector is incompatible with its element schema.";
    private const string PairedCodes = """{"schemas":["urn:example:item"],"codes":["ab","ac","bc","ab"]}""";

    private const string MixedCase =
        """{"schemas":["urn:example:item"],"labels":["x","X","y"],"codes":["x","X","y"]}""";

    private const string WithEmptyText = """{"schemas":["urn:example:item"],"labels":["a",""]}""";

    private const string FalseAndZero =
        """{"schemas":["urn:example:item"],"flags":[false,true,false],"counts":[0,1,0],"blobs":["","AQ=="]}""";

    [Theory]
    [InlineData("value sw \\\"a\\\" and value ew \\\"b\\\"", """["ac","bc"]""")]
    [InlineData("value eq \\\"ac\\\" or value eq \\\"bc\\\"", """["ab","ab"]""")]
    [InlineData("not (value sw \\\"a\\\")", """["ab","ac","ab"]""")]
    [InlineData("(value sw \\\"a\\\" or value sw \\\"b\\\") and not (value ew \\\"c\\\")", """["ac","bc"]""")]
    [InlineData("value sw \\\"a\\\" or value sw \\\"b\\\" and not (value ew \\\"c\\\")", """["bc"]""")]
    public void Apply_RemovalBySelectorCombiningConditions_RemovesTheValuesMeetingAllOfThemAtOnce(
        string selector,
        string remaining
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"codes[{{selector}}]"}""";

        // Act
        var result = Apply(PairedCodes, operation);

        // Assert
        Assert.Equal(
            remaining,
            result
                .Resource
                .GetProperty("codes")
                .GetRawText());
    }

    [Fact]
    public void Apply_RemovalByConditionsMetOnlyByDifferentValues_RemovesNothing()
    {
        // Arrange
        const string operation = """{"op":"remove","path":"codes[value eq \"ab\" and value eq \"ac\"]"}""";

        // Act
        var result = Apply(PairedCodes, operation);

        // Assert
        Assert.Equal(["ab", "ac", "bc", "ab"], Texts(result.Resource, "codes"));
        Assert.False(result.Changed);
    }

    [Fact]
    public void Apply_ReplacementByConditionsMetOnlyByDifferentValues_ThrowsNoTarget()
    {
        // Arrange
        const string operation =
            """{"op":"replace","path":"codes[value eq \"ab\" and value eq \"ac\"]","value":"zz"}""";

        // Act
        var error = RecordRejection(PairedCodes, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal(NoTargetDetail, failure.Message);
    }

    [Theory]
    [InlineData("flags")]
    [InlineData("counts")]
    public void Apply_RemovalOfThePresentValuesFromAListHoldingFalseOrZero_RemovesEveryValue(
        string list
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{list}}[value pr]"}""";

        // Act
        var result = Apply(FalseAndZero, operation);

        // Assert
        Assert.False(result.Resource.TryGetProperty(list, out _));
    }

    [Theory]
    [InlineData("flags")]
    [InlineData("counts")]
    public void Apply_RemovalOfTheAbsentValuesFromAListHoldingFalseOrZero_RemovesNothing(
        string list
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{list}}[not (value pr)]"}""";

        // Act
        var result = Apply(FalseAndZero, operation);

        // Assert
        Assert.Equal(
            3,
            result
                .Resource
                .GetProperty(list)
                .GetArrayLength());

        Assert.False(result.Changed);
    }

    [Theory]
    [InlineData("flags", "false", "[true]")]
    [InlineData("counts", "0", "[1]")]
    public void Apply_RemovalOfFalseOrZeroByEquality_RemovesExactlyThoseValues(
        string list,
        string literal,
        string remaining
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{list}}[value eq {{literal}}]"}""";

        // Act
        var result = Apply(FalseAndZero, operation);

        // Assert
        Assert.Equal(
            remaining,
            result
                .Resource
                .GetProperty(list)
                .GetRawText());
    }

    [Theory]
    [InlineData("labels", WithEmptyText, """[""]""")]
    [InlineData("blobs", FalseAndZero, """[""]""")]
    public void Apply_RemovalOfThePresentValuesFromAListHoldingAnEmptyValue_KeepsTheEmptyValue(
        string list,
        string resource,
        string remaining
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{list}}[value pr]"}""";

        // Act
        var result = Apply(resource, operation);

        // Assert
        Assert.Equal(
            remaining,
            result
                .Resource
                .GetProperty(list)
                .GetRawText());
    }

    [Theory]
    [InlineData("not (value pr)")]
    [InlineData("value eq \\\"\\\"")]
    public void Apply_RemovalSelectingTheEmptyString_RemovesOnlyTheEmptyString(
        string selector
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"labels[{{selector}}]"}""";

        // Act
        var result = Apply(WithEmptyText, operation);

        // Assert
        Assert.Equal(["a"], Texts(result.Resource, "labels"));
    }

    [Fact]
    public void Apply_ReplacementOfTheSelectedEmptyString_AssignsTheValueToIt()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"labels[value eq \"\"]","value":"filled"}""";

        // Act
        var result = Apply(WithEmptyText, operation);

        // Assert
        Assert.Equal(["a", "filled"], Texts(result.Resource, "labels"));
    }

    [Theory]
    [InlineData("labels", WithEmptyText)]
    [InlineData("flags", FalseAndZero)]
    [InlineData("counts", FalseAndZero)]
    public void Apply_RemovalOfValuesEqualToNull_SelectsNoStoredValue(
        string list,
        string resource
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{list}}[value eq null]"}""";
        using var original = JsonDocument.Parse(resource);

        // Act
        var result = Apply(resource, operation);

        // Assert
        Assert.Equal(
            original
                .RootElement
                .GetProperty(list)
                .GetRawText(),
            result
                .Resource
                .GetProperty(list)
                .GetRawText());

        Assert.False(result.Changed);
    }

    [Theory]
    [InlineData("labels", WithEmptyText)]
    [InlineData("flags", FalseAndZero)]
    [InlineData("counts", FalseAndZero)]
    public void Apply_RemovalOfValuesNotEqualToNull_SelectsEveryStoredValue(
        string list,
        string resource
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{list}}[value ne null]"}""";

        // Act
        var result = Apply(resource, operation);

        // Assert
        Assert.False(result.Resource.TryGetProperty(list, out _));
    }

    [Theory]
    [InlineData("labels[value gt null]")]
    [InlineData("labels[value co null]")]
    [InlineData("flags[value gt false]")]
    [InlineData("counts[value eq \\\"0\\\"]")]
    [InlineData("flags[value eq \\\"false\\\"]")]
    public void Apply_SelectorPairingTheElementTypeWithAnUnfitOperatorOrLiteralOnAnUnassignedList_ThrowsInvalidFilter(
        string path
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{path}}"}""";

        // Act
        var error = RecordRejection(NoLabels, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidFilter"), (failure.Status, failure.ScimType));
        Assert.Equal(SelectorSchemaDetail, failure.Message);
    }

    [Theory]
    [InlineData("not (value pr)", NoLabels)]
    [InlineData("value eq null", NoLabels)]
    [InlineData("value ne null", NoLabels)]
    [InlineData("value pr", NoLabels)]
    [InlineData("not (value pr)", """{"schemas":["urn:example:item"],"labels":[]}""")]
    [InlineData("value eq null", """{"schemas":["urn:example:item"],"labels":[]}""")]
    [InlineData("not (value pr)", """{"schemas":["urn:example:item"],"labels":null}""")]
    [InlineData("value eq null", """{"schemas":["urn:example:item"],"labels":null}""")]
    public void Apply_RemovalFromAnUnassignedList_SelectsNothingWhateverTheSelector(
        string selector,
        string resource
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"labels[{{selector}}]"}""";

        // Act
        var result = Apply(resource, operation);

        // Assert
        Assert.False(result.Changed);
        Assert.Equal(resource, result.Resource.GetRawText());
    }

    [Theory]
    [InlineData("add", "not (value pr)", NoLabels)]
    [InlineData("replace", "not (value pr)", NoLabels)]
    [InlineData("add", "value eq null", NoLabels)]
    [InlineData("replace", "value eq null", NoLabels)]
    [InlineData("add", "not (value pr)", """{"schemas":["urn:example:item"],"labels":[]}""")]
    [InlineData("replace", "value eq null", """{"schemas":["urn:example:item"],"labels":null}""")]
    public void Apply_AssignmentToAnUnassignedList_ThrowsNoTargetWhateverTheSelector(
        string op,
        string selector,
        string resource
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[{{selector}}]","value":"made"}""";

        // Act
        var error = RecordRejection(resource, operation);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal(NoTargetDetail, failure.Message);
    }

    [Theory]
    [InlineData("labels[value eq \"a\"]")]
    [InlineData("value eq \"a\"")]
    [InlineData("labels.value eq \"a\"")]
    public void Bind_SearchFilterNamingTheElementOfASimpleList_ThrowsInvalidFilter(
        string filter
    )
    {
        // Arrange
        var parsed = ParseFilter(filter);

        // Act
        var error = Record.Exception(() => new ScimFilterEvaluator().Bind(parsed, s_item));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidFilter"), (failure.Status, failure.ScimType));
        Assert.Equal("The filter cannot be applied to this schema path.", failure.Message);
    }

    [Theory]
    [InlineData("labels eq \"a\"", true)]
    [InlineData("labels eq \"none\"", false)]
    public void Bind_SearchFilterComparingASimpleListAsAWhole_MatchesByItsValues(
        string filter,
        bool expected
    )
    {
        // Arrange
        var parsed = ParseFilter(filter);
        using var resource = JsonDocument.Parse(TwoLabels);

        // Act
        var matched = new ScimFilterEvaluator()
            .Bind(parsed, s_item)(resource.RootElement);

        // Assert
        Assert.Equal(expected, matched);
    }

    private static ScimFilter ParseFilter(
        string text
    ) => ScimFilterParser.TryParse(text, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The filter of the case does not parse.");
}
