using System.Collections.Immutable;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchPrimitiveSelectorTests
{
    private const string NoTargetDetail = "No current value matches the PATCH selector.";
    private const string RepeatedLabels = """{"schemas":["urn:example:item"],"labels":["a","b","a","c"]}""";
    private const string TwoLabels = """{"schemas":["urn:example:item"],"labels":["a","b"]}""";
    private const string NoLabels = """{"schemas":["urn:example:item"],"title":"kept"}""";

    private static readonly ScimResourceTypeDefinition s_item = new(
        "Item",
        "/Items",
        new ScimSchemaDefinition(
            "urn:example:item",
            "Item",
            [
                new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true),
                new ScimAttributeDefinition("codes", ScimAttributeType.Text, multiValued: true, caseExact: true),
                new ScimAttributeDefinition("flags", ScimAttributeType.Boolean, multiValued: true),
                new ScimAttributeDefinition("counts", ScimAttributeType.WholeNumber, multiValued: true),
                new ScimAttributeDefinition("blobs", ScimAttributeType.Binary, multiValued: true),
                new ScimAttributeDefinition("title", ScimAttributeType.Text),
            ]));

    private static readonly ScimResourceTypeDefinition s_strict = new(
        "Strict",
        "/Stricts",
        new ScimSchemaDefinition(
            "urn:example:strict",
            "Strict",
            [new ScimAttributeDefinition("needed", ScimAttributeType.Text, multiValued: true, required: true)]));

    [Fact]
    public void Apply_EarlierOperationCreatesTheValueALaterSelectedAddNames_EditsTheCreatedValue()
    {
        // Arrange
        const string operations = """
            {"op":"add","path":"labels","value":["new"]},
            {"op":"add","path":"labels[value eq \"new\"]","value":"made"}
            """;

        // Act
        var result = Apply(NoLabels, operations);

        // Assert
        Assert.Equal(["made"], Texts(result.Resource, "labels"));
        Assert.True(result.Changed);
    }

    [Fact]
    public void Apply_SelectedAddBeforeTheOperationCreatingItsValue_ThrowsNoTargetAndKeepsTheOriginal()
    {
        // Arrange
        using var original = JsonDocument.Parse(NoLabels);
        var resource = original.RootElement;
        var operations = Parse(
            """
            {"op":"add","path":"title","value":"transient"},
            {"op":"add","path":"labels[value eq \"new\"]","value":"made"},
            {"op":"add","path":"labels","value":["new"]}
            """);

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            resource,
            s_item,
            operations,
            new ScimFilterEvaluator()));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal(NoTargetDetail, failure.Message);
        Assert.Equal(NoLabels, original.RootElement.GetRawText());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_ValueEditedOutOfItsOwnSelection_KeepsTheChange(
        string op
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"b\"]","value":"c"}""";

        // Act
        var result = Apply(TwoLabels, operation);

        // Assert
        Assert.Equal(["a", "c"], Texts(result.Resource, "labels"));
        Assert.True(result.Changed);
    }

    [Fact]
    public void Apply_RemovalRepeatingASelectionItsValueWasEditedOutOf_KeepsTheEditedValue()
    {
        // Arrange
        const string operations = """
            {"op":"replace","path":"labels[value eq \"b\"]","value":"c"},
            {"op":"remove","path":"labels[value eq \"b\"]"}
            """;

        // Act
        var result = Apply(TwoLabels, operations);

        // Assert
        Assert.Equal(["a", "c"], Texts(result.Resource, "labels"));
    }

    [Fact]
    public void Apply_LaterOperationSelectingTheEditedValue_ContinuesFromTheIntermediateState()
    {
        // Arrange
        const string operations = """
            {"op":"replace","path":"labels[value eq \"b\"]","value":"c"},
            {"op":"replace","path":"labels[value eq \"c\"]","value":"d"}
            """;

        // Act
        var result = Apply(TwoLabels, operations);

        // Assert
        Assert.Equal(["a", "d"], Texts(result.Resource, "labels"));
    }

    [Fact]
    public void Apply_ReplacementRepeatingASelectionItsValueWasEditedOutOf_ThrowsNoTargetAndKeepsTheOriginal()
    {
        // Arrange
        using var original = JsonDocument.Parse(TwoLabels);
        var resource = original.RootElement;
        var operations = Parse(
            """
            {"op":"replace","path":"labels[value eq \"b\"]","value":"c"},
            {"op":"replace","path":"labels[value eq \"b\"]","value":"d"}
            """);

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            resource,
            s_item,
            operations,
            new ScimFilterEvaluator()));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (failure.Status, failure.ScimType));
        Assert.Equal(NoTargetDetail, failure.Message);
        Assert.Equal(TwoLabels, original.RootElement.GetRawText());
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"labels[value eq \"a\"]"}""")]
    [InlineData("""{"op":"replace","path":"labels[value eq \"a\"]","value":null}""")]
    [InlineData("""{"op":"add","path":"labels[value eq \"a\"]","value":null}""")]
    public void Apply_RemovalOfASelectedValueStoredTwice_RemovesBothOccurrencesAndKeepsTheOthersInOrder(
        string operation
    )
    {
        // Act
        var result = Apply(RepeatedLabels, operation);

        // Assert
        Assert.Equal(["b", "c"], Texts(result.Resource, "labels"));
        Assert.True(result.Changed);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_AssignmentToASelectedValueStoredTwice_SetsBothOccurrencesAndNoOther(
        string op
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"a\"]","value":"z"}""";

        // Act
        var result = Apply(RepeatedLabels, operation);

        // Assert
        Assert.Equal(["z", "b", "z", "c"], Texts(result.Resource, "labels"));
        Assert.True(result.Changed);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_AssignmentOfAValueStoredOutsideTheSelection_ChangesTheSelectedValueAndKeepsBoth(
        string op
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"b\"]","value":"a"}""";

        // Act
        var result = Apply(RepeatedLabels, operation);

        // Assert
        Assert.Equal(["a", "a", "a", "c"], Texts(result.Resource, "labels"));
        Assert.True(result.Changed);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_AssignmentOfTheirOwnValueToTheSelectedOccurrences_ReportsNoChange(
        string op
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{op}}","path":"labels[value eq \"a\"]","value":"a"}""";

        // Act
        var result = Apply(RepeatedLabels, operation);

        // Assert
        Assert.Equal(["a", "b", "a", "c"], Texts(result.Resource, "labels"));
        Assert.False(result.Changed);
    }

    [Theory]
    [InlineData("vAlUe eq \\\"b\\\"", "labels")]
    [InlineData("value eq \\\"b\\\"", "urn:example:item:labels")]
    public void Apply_SelectorNamingTheElementInAnotherCaseOrBelowTheSchemaUrn_SelectsTheSameValues(
        string selector,
        string list
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"{{list}}[{{selector}}]"}""";

        // Act
        var result = Apply(RepeatedLabels, operation);

        // Assert
        Assert.Equal(["a", "a", "c"], Texts(result.Resource, "labels"));
    }

    private static ScimPatchResult Apply(
        string json,
        string operations,
        ScimResourceTypeDefinition? type = null
    )
    {
        using var current = JsonDocument.Parse(json);

        return ScimPatchApplicator.Apply(
            current.RootElement,
            type ?? s_item,
            Parse(operations, type),
            new ScimFilterEvaluator());
    }

    private static ImmutableArray<ScimPatchOperation> Parse(
        string operations,
        ScimResourceTypeDefinition? type = null
    )
    {
        using var document = JsonDocument.Parse(
            $$"""{"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[{{operations}}]}""");

        return ScimPatchParser.ParseElement(document.RootElement, type ?? s_item);
    }

    private static Exception? RecordRejection(
        string json,
        string operations,
        ScimResourceTypeDefinition? type = null
    ) => Record.Exception(() => Apply(json, operations, type));

    private static string[] Texts(
        JsonElement resource,
        string list
    ) => resource
        .GetProperty(list)
        .EnumerateArray()
        .Select(entry => entry.GetRawText())
        .Select(text => text.Trim('"'))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
