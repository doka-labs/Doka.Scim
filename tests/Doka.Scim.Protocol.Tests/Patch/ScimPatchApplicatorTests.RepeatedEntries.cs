using System.Text.Json;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string FixedEntries =
        """{"schemas":["urn:example:catalog"],"fixed":[{"name":"a","size":1},{"name":"b","size":2}]}""";

    private static readonly ScimResourceTypeDefinition s_catalog = new(
        "Catalog",
        "/Catalogs",
        new ScimSchemaDefinition(
            "urn:example:catalog",
            "Catalog",
            [
                Entries("folded", new ScimAttributeDefinition("value", ScimAttributeType.Text)),
                Entries("exact", new ScimAttributeDefinition("value", ScimAttributeType.Text, caseExact: true)),
                Entries("amounts", new ScimAttributeDefinition("amount", ScimAttributeType.FractionalNumber)),
                Entries("moments", new ScimAttributeDefinition("at", ScimAttributeType.DateTime)),
                Entries(
                    "tagged",
                    new ScimAttributeDefinition("name", ScimAttributeType.Text),
                    new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true)),
                Entries(
                    "typed",
                    new ScimAttributeDefinition("type", ScimAttributeType.Text),
                    new ScimAttributeDefinition("value", ScimAttributeType.Text),
                    new ScimAttributeDefinition("display", ScimAttributeType.Text)),
                new ScimAttributeDefinition("words", ScimAttributeType.Text, multiValued: true),
                new ScimAttributeDefinition(
                    "fixed",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    mutability: ScimMutability.Immutable,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("name", ScimAttributeType.Text),
                        new ScimAttributeDefinition("size", ScimAttributeType.WholeNumber),
                    ]),
            ]));

    [Theory]
    [InlineData("folded", """{"value":"Alpha"}""", """{"value":"ALPHA"}""", 1)]
    [InlineData("exact", """{"value":"Alpha"}""", """{"value":"ALPHA"}""", 2)]
    [InlineData("exact", """{"value":"Alpha"}""", """{"value":"Alpha"}""", 1)]
    [InlineData("folded", """{"value":"\u00e9"}""", """{"value":"E\u0301"}""", 1)]
    [InlineData("exact", """{"value":"\u00e9"}""", """{"value":"e\u0301"}""", 2)]
    [InlineData("amounts", """{"amount":1.0}""", """{"amount":1.00}""", 1)]
    [InlineData("amounts", """{"amount":1.0}""", """{"amount":1.5}""", 2)]
    [InlineData("moments", """{"at":"2025-01-01T00:00:00Z"}""", """{"at":"2025-01-01T01:00:00+01:00"}""", 1)]
    [InlineData("tagged", """{"name":"a","tags":["x","y"]}""", """{"name":"a","tags":["X","Y"]}""", 1)]
    [InlineData("tagged", """{"name":"a","tags":["x","y"]}""", """{"name":"a","tags":["y","x"]}""", 2)]
    [InlineData("tagged", """{"name":"a","tags":["x"]}""", """{"NAME":"a","Tags":["x"]}""", 1)]
    [InlineData("typed", """{"type":"work","value":"a"}""", """{"type":"home","value":"a"}""", 2)]
    [InlineData("typed", """{"type":"work","value":"a"}""", """{"TYPE":"Work","Value":"A"}""", 1)]
    [InlineData("typed", """{"value":"a","display":"A"}""", """{"value":"a","type":"work"}""", 2)]
    [InlineData("words", "\"Alpha\"", "\"alpha\"", 1)]
    [InlineData("words", "\"Alpha\"", "\"beta\"", 2)]
    public void Apply_AddOfASecondEntry_AppendsItOnlyWhenItIsAnotherValue(
        string attribute,
        string stored,
        string added,
        int count
    )
    {
        // Arrange
        var current = $$"""{"schemas":["urn:example:catalog"],"{{attribute}}":[{{stored}}]}""";

        // Act
        var result = Apply(current, s_catalog, $$"""{"op":"add","path":"{{attribute}}","value":[{{added}}]}""");

        // Assert
        var entries = result.Resource.GetProperty(attribute);
        Assert.Equal(count, entries.GetArrayLength());
        Assert.True(JsonElement.DeepEquals(Element(stored), entries[0]));
    }

    [Fact]
    public void Apply_AddRepeatingAValueInsideTheRequest_KeepsTheFirstOfEachInRequestOrder()
    {
        // Act
        var result = Apply(
            """{"schemas":["urn:example:catalog"],"folded":[{"value":"stored"}]}""",
            s_catalog,
            """
            {"op":"add","path":"folded","value":[
                {"value":"c"},{"value":"a"},{"value":"Stored"},{"value":"C"},{"value":"b"},{"value":"A"}]}
            """);

        // Assert
        Assert.Equal(
            ["stored", "c", "a", "b"],
            result
                .Resource
                .GetProperty("folded")
                .EnumerateArray()
                .Select(entry => entry
                    .GetProperty("value")
                    .GetString())
                .ToArray());
    }

    [Theory]
    [InlineData("""[{"name":"B","size":2}]""")]
    [InlineData("""[{"name":"b","size":2},{"name":"a","size":1}]""")]
    public void Apply_AddRepeatingEntriesOfAnImmutableList_ChangesNothing(
        string repeated
    )
    {
        // Act
        var result = Apply(FixedEntries, s_catalog, AddFixed(repeated));

        // Assert
        Assert.False(result.Changed);
    }

    [Theory]
    [InlineData("""[{"name":"c","size":3}]""", "mutability")]
    [InlineData("""[{"name":"a","size":"large"}]""", "invalidValue")]
    [InlineData("""[{"size":"large"}]""", "invalidValue")]
    public void Apply_AddOfAnotherEntryToAnImmutableList_ThrowsTheReason(
        string added,
        string reason
    )
    {
        // Act
        var error = Record.Exception(() => Apply(FixedEntries, s_catalog, AddFixed(added)));

        // Assert
        Assert.Equal(
            reason,
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    private static string AddFixed(
        string value
    ) => $$"""{"op":"add","path":"fixed","value":{{value}}}""";

    private static ScimAttributeDefinition Entries(
        string name,
        params ScimAttributeDefinition[] children
    ) => new(name, ScimAttributeType.Complex, multiValued: true, subAttributes: children);
}
