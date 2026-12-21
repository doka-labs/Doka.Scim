using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string TwoChannels =
        """{"schemas":["urn:example:contact"],"channels":[{"value":"first"},{"value":"last"}]}""";

    private const string RemoveFirstChannel = """{"op":"remove","path":"channels[value eq \"first\"]"}""";

    private const string StampedLabel =
        """{"schemas":["urn:example:asset"],"labels":[{"label":"Alpha","kind":"work","stamp":"server"}]}""";

    private static readonly ScimResourceTypeDefinition s_requiredChannels = new(
        "Contact",
        "/Contacts",
        new ScimSchemaDefinition(
            "urn:example:contact",
            "Contact",
            [
                new ScimAttributeDefinition(
                    "channels",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    required: true,
                    subAttributes: [new ScimAttributeDefinition("value", ScimAttributeType.Text, required: true)]),
            ]));

    private static readonly ScimResourceTypeDefinition s_stampedLabels = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "labels",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("kind", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "stamp",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                    ]),
            ]));

    [Fact]
    public void Apply_RemovalOfOneOfTwoRequiredEntries_KeepsTheOtherEntry()
    {
        // Act
        var reduced = Apply(TwoChannels, s_requiredChannels, RemoveFirstChannel);

        // Assert
        Assert.Equal(
            "last",
            Assert
                .Single(
                    reduced
                        .Resource
                        .GetProperty("channels")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData("channels")]
    [InlineData("""channels[value eq "last"]""")]
    [InlineData("""channels[value eq "last"].value""")]
    public void Apply_RemovalOfTheLastRequiredEntry_ThrowsMutability(
        string path
    )
    {
        // Arrange
        var reduced = Apply(TwoChannels, s_requiredChannels, RemoveFirstChannel);
        var operation = JsonSerializer.Serialize(
            new
            {
                op = "remove",
                path,
            });

        var operations = Parse(s_requiredChannels, operation);

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            reduced.Resource,
            s_requiredChannels,
            operations,
            new ScimFilterEvaluator()));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Fact]
    public void Apply_AddRepeatingTheClientChildrenOfAnExistingEntry_ChangesNothing()
    {
        // Arrange
        const string operation = """{"op":"add","path":"labels","value":[{"label":"alpha","kind":"work"}]}""";
        var original = Element(StampedLabel);

        // Act
        var repeated = Apply(StampedLabel, s_stampedLabels, operation);

        // Assert
        Assert.False(repeated.Changed);
        Assert.True(JsonElement.DeepEquals(original, repeated.Resource));
    }

    [Fact]
    public void Apply_AddOfAnEntryWithFewerChildrenThanAnExistingOne_AppendsADistinctEntry()
    {
        // Arrange
        const string operation = """{"op":"add","path":"labels","value":[{"label":"alpha"}]}""";

        // Act
        var distinct = Apply(StampedLabel, s_stampedLabels, operation);

        // Assert
        Assert.True(distinct.Changed);
        Assert.Equal(
            2,
            distinct
                .Resource
                .GetProperty("labels")
                .GetArrayLength());
    }

    [Fact]
    public void Apply_AddSupplyingAReadOnlyChild_ThrowsMutability()
    {
        // Arrange
        const string operation =
            """{"op":"add","path":"labels","value":[{"label":"alpha","kind":"work","stamp":"server"}]}""";

        // Act
        var error = Record.Exception(() => Apply(StampedLabel, s_stampedLabels, operation));

        // Assert
        var forbidden = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", forbidden.ScimType);
    }
}
