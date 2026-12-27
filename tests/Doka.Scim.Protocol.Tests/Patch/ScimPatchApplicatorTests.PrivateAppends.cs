using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private static readonly ScimResourceTypeDefinition s_privateTokens = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "tokens",
                    ScimAttributeType.Text,
                    multiValued: true,
                    returned: ScimReturned.Never),
            ]));

    [Fact]
    public void AppendPrivateElements_LargeOverlappingAddition_KeepsTheOrderAndAppendsOnlyNewValues()
    {
        // Arrange
        var field = ScimPrivateFieldPath.Bind(s_privateTokens, "/tokens");
        var previous = Tokens("a", 0);
        var additions = Tokens("A", 5000);

        // Act
        var merged = ScimPatchApplicator.AppendPrivateElements(field, previous, additions, new ScimFilterEvaluator());

        // Assert
        Assert.NotNull(merged);
        Assert.Equal(15000, merged.Value.GetArrayLength());
        Assert.Equal(
            "a5000",
            merged
                .Value[5000]
                .GetString());

        Assert.Equal(
            "A10000",
            merged
                .Value[10000]
                .GetString());
    }

    [Fact]
    public void AppendPrivateElements_AdditionAlreadyContainedInTheMergedList_ReturnsNull()
    {
        // Arrange
        var field = ScimPrivateFieldPath.Bind(s_privateTokens, "/tokens");
        var additions = Tokens("A", 5000);
        var merged =
            ScimPatchApplicator.AppendPrivateElements(field, Tokens("a", 0), additions, new ScimFilterEvaluator())
            ?? throw new InvalidOperationException("The first addition must change the list.");

        // Act
        var repeated = ScimPatchApplicator.AppendPrivateElements(field, merged, additions, new ScimFilterEvaluator());

        // Assert
        Assert.Null(repeated);
    }

    [Theory]
    [InlineData(ScimAttributeType.Reference, "Users/A", "https://example.test/scim/v2/Users/A")]
    [InlineData(ScimAttributeType.DateTime, "2024-01-01T00:00:00.123400Z", "2024-01-01T01:00:00.1234+01:00")]
    [InlineData(ScimAttributeType.DateTime, "2024-01-01T01:00:00", "2024-01-01T01:00:00.000")]
    public void AppendPrivateElements_SingleValueEquivalentToTheStoredOne_ReturnsNull(
        ScimAttributeType kind,
        string stored,
        string equivalent
    )
    {
        // Act
        var merged = AppendToStored(kind, stored, equivalent);

        // Assert
        Assert.Null(merged);
    }

    [Theory]
    [InlineData(ScimAttributeType.Reference, "Users/A", "https://example.test/scim/v2/Users/A")]
    [InlineData(ScimAttributeType.DateTime, "2024-01-01T00:00:00.123400Z", "2024-01-01T01:00:00.1234+01:00")]
    [InlineData(ScimAttributeType.DateTime, "2024-01-01T01:00:00", "2024-01-01T01:00:00.000")]
    public void AppendPrivateElements_BatchOfAnEquivalentAndTheStoredValue_ReturnsNull(
        ScimAttributeType kind,
        string stored,
        string equivalent
    )
    {
        // Act
        var merged = AppendToStored(kind, stored, equivalent, stored);

        // Assert
        Assert.Null(merged);
    }

    [Theory]
    [InlineData(ScimAttributeType.Reference, "Users/A", "Users/a")]
    [InlineData(ScimAttributeType.DateTime, "2024-01-01T00:00:00.123400Z", "2024-01-01T00:00:00.123400001Z")]
    [InlineData(ScimAttributeType.DateTime, "2024-01-01T01:00:00", "2024-01-01T01:00:00Z")]
    public void AppendPrivateElements_SingleDistinctValue_ReturnsAList(
        ScimAttributeType kind,
        string stored,
        string distinct
    )
    {
        // Act
        var single = AppendToStored(kind, stored, distinct);

        // Assert
        Assert.NotNull(single);
    }

    [Theory]
    [InlineData(ScimAttributeType.Reference, "Users/A", "https://example.test/scim/v2/Users/A", "Users/a")]
    [InlineData(
        ScimAttributeType.DateTime,
        "2024-01-01T00:00:00.123400Z",
        "2024-01-01T01:00:00.1234+01:00",
        "2024-01-01T00:00:00.123400001Z")]
    [InlineData(ScimAttributeType.DateTime, "2024-01-01T01:00:00", "2024-01-01T01:00:00.000", "2024-01-01T01:00:00Z")]
    public void AppendPrivateElements_BatchRepeatingADistinctValue_EqualsTheSingleAdditionOfThatValue(
        ScimAttributeType kind,
        string stored,
        string equivalent,
        string distinct
    )
    {
        // Arrange
        var single = AppendToStored(kind, stored, distinct)
            ?? throw new InvalidOperationException("The single addition must change the list.");

        // Act
        var batch = AppendToStored(kind, stored, equivalent, distinct, distinct);

        // Assert
        Assert.NotNull(batch);
        Assert.True(JsonElement.DeepEquals(single, batch.Value));
        Assert.Equal(
            [stored, distinct],
            batch
                .Value
                .EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Theory]
    [InlineData("first")]
    [InlineData("first", "second")]
    public void AppendPrivateElements_NoStoredList_ReturnsTheAddedValuesInOrder(
        params string[] added
    )
    {
        // Arrange
        var field = ScimPrivateFieldPath.Bind(s_privateTokens, "/tokens");
        var additions = JsonSerializer.SerializeToElement(added);

        // Act
        var merged = ScimPatchApplicator.AppendPrivateElements(field, default, additions, new ScimFilterEvaluator());

        // Assert
        Assert.NotNull(merged);
        Assert.Equal(
            added,
            merged
                .Value
                .EnumerateArray()
                .Select(value => value.GetString()));
    }

    private static JsonElement Tokens(
        string prefix,
        int start
    ) => JsonSerializer.SerializeToElement(
        Enumerable
            .Range(start, 10000)
            .Select(index => prefix + index));

    private static JsonElement? AppendToStored(
        ScimAttributeType kind,
        string stored,
        params string[] values
    )
    {
        var type = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "values",
                        kind,
                        multiValued: true,
                        returned: ScimReturned.Never,
                        referenceTypes: kind == ScimAttributeType.Reference
                            ? ["uri"]
                            : null),
                ]));

        return ScimPatchApplicator.AppendPrivateElements(
            ScimPrivateFieldPath.Bind(type, "/values"),
            JsonSerializer.SerializeToElement(new[] { stored }),
            JsonSerializer.SerializeToElement(values),
            new ScimFilterEvaluator(serviceBase: new Uri("https://example.test/scim/v2/")));
    }
}
