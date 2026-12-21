using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimReplacementTests
{
    private static readonly ScimResourceTypeDefinition s_originSamples = new(
        "Metric",
        "/Metrics",
        new ScimSchemaDefinition(
            "urn:example:Metric",
            "Metric",
            [
                new ScimAttributeDefinition(
                    "samples",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition("value", ScimAttributeType.WholeNumber),
                        new ScimAttributeDefinition(
                            "origin",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                    ]),
            ]));

    [Fact]
    public void Apply_WholeListMovingAnImmutablePrimaryToAnotherEntry_ThrowsMutability()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
            "Entry",
            "/Entries",
            new ScimSchemaDefinition(
                "urn:example:Entry",
                "Entry",
                [
                    new ScimAttributeDefinition(
                        "routes",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("value", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "primary",
                                ScimAttributeType.Boolean,
                                mutability: ScimMutability.Immutable),
                        ]),
                ]));

        var prior = Element("""{"routes":[{"value":"west","primary":true},{"value":"east"}]}""");
        var request = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:example:Entry"],"routes":[{"value":"east","primary":true},{"value":"west"}]}
                """u8.ToArray(),
            type);

        // Act
        var error = Record.Exception(() => ScimReplacement.Apply(prior, type, request));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (failure.Status, failure.ScimType));
    }

    [Fact]
    public void Apply_ReorderedOwnersWithArrayValuedKeys_KeepTheirOwnImmutableFields()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
            "Entry",
            "/Entries",
            new ScimSchemaDefinition(
                "urn:example:Entry",
                "Entry",
                [
                    new ScimAttributeDefinition(
                        "routes",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("type", ScimAttributeType.Text),
                            new ScimAttributeDefinition("value", ScimAttributeType.Text, multiValued: true),
                            new ScimAttributeDefinition(
                                "serial",
                                ScimAttributeType.Text,
                                mutability: ScimMutability.Immutable),
                        ]),
                ]));

        var current = Element(
            """
            {"routes":[{"type":"work","value":["West","East"],"serial":"A"},{"type":"work","value":["East","West"],
            "serial":"B"}]}
            """);

        var input = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:example:Entry"],"routes":[{"type":"work","value":["east","WEST"]},{"type":"work",
                "value":["WEST","east"]}]}
                """u8.ToArray(),
            type);

        // Act
        var routes = ScimReplacement
            .Apply(current, type, input)
            .WritableAttributes
            .GetProperty("routes");

        // Assert
        Assert.Equal(
            "B",
            routes[0]
                .GetProperty("serial")
                .GetString());

        Assert.Equal(
            "A",
            routes[1]
                .GetProperty("serial")
                .GetString());
    }

    [Fact]
    public void Apply_KeylessElementsSharingAComparisonKey_MatchOnTheirOtherFields()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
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
                            new ScimAttributeDefinition("number", ScimAttributeType.WholeNumber),
                            new ScimAttributeDefinition(
                                "stamp",
                                ScimAttributeType.Text,
                                mutability: ScimMutability.ReadOnly),
                        ]),
                ]));

        var before = JsonSerializer.SerializeToElement(
            new
            {
                labels = new[]
                {
                    new
                    {
                        label = "Stra\u00dfe",
                        number = 1,
                        stamp = "first",
                    },
                    new
                    {
                        label = "STRASSE",
                        number = 2,
                        stamp = "second",
                    },
                },
            });

        var input = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:example:asset"],"labels":[{"label":"strasse","number":2},{"label":"Strasse",
                "number":1},{"label":"STRASSE","number":3}]}
                """u8.ToArray(),
            type);

        // Act
        var labels = ScimReplacement
            .Apply(before, type, input)
            .WritableAttributes
            .GetProperty("labels");

        // Assert
        Assert.Equal(
            "second",
            labels[0]
                .GetProperty("stamp")
                .GetString());

        Assert.Equal(
            "first",
            labels[1]
                .GetProperty("stamp")
                .GetString());

        Assert.False(
            labels[2]
                .TryGetProperty("stamp", out _));
    }

    [Fact]
    public void Apply_ReorderedNumericValuesOfGrowingSize_RetainTheirOwnersWithBoundedAllocationGrowth()
    {
        // Act
        var warmUp = Measure(16);
        var small = Measure(64);
        var large = Measure(256);

        // Assert
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"PUT allocations for 64 and 256 entries: {small.Allocated} and {large.Allocated} bytes.");

        Assert.Equal(16, warmUp.Samples.Count);
        Assert.Equal(DescendingSamples(16), warmUp.Samples);
        Assert.Equal(64, small.Samples.Count);
        Assert.Equal(DescendingSamples(64), small.Samples);
        Assert.Equal(256, large.Samples.Count);
        Assert.Equal(DescendingSamples(256), large.Samples);
        Assert.True(
            large.Allocated < 8 * small.Allocated,
            $"PUT allocations for 64 and 256 entries: {small.Allocated} and {large.Allocated} bytes.");
    }

    [Fact]
    public void Apply_ReorderedMembers_RetainEachMembersDisplayByMemberId()
    {
        // Arrange
        var old = JsonSerializer.SerializeToElement(
            new
            {
                displayName = "g",
                members = new[]
                {
                    new
                    {
                        value = "a",
                        display = "first",
                    },
                    new
                    {
                        value = "b",
                        display = "second",
                    },
                },
            });

        var input = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"g","members":[{"value":"b"},
                {"value":"a"}]}
                """u8.ToArray(),
            ScimIdentityResourceTypes.Group);

        // Act
        var desired = ScimReplacement
            .Apply(old, ScimIdentityResourceTypes.Group, input)
            .WritableAttributes
            .GetProperty("members");

        // Assert
        Assert.Equal(
            "second",
            desired[0]
                .GetProperty("display")
                .GetString());

        Assert.Equal(
            "first",
            desired[1]
                .GetProperty("display")
                .GetString());
    }

    private static List<(int Value, string? Origin)> DescendingSamples(
        int count
    ) => Enumerable
        .Range(0, count)
        .Reverse()
        .Select(value => (value, (string?)("source-" + value)))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToList();

    private static (long Allocated, List<(int Value, string? Origin)> Samples) Measure(
        int count
    )
    {
        // WHY: The stored and the replacing document each need their own pass over the keys, so the keys are
        // materialized once.
        var keys = Enumerable
            .Range(0, count)
            .ToArray();

        var old = JsonSerializer.SerializeToElement(
            new
            {
                samples = keys.Select(value => new
                {
                    type = "work",
                    value,
                    origin = "source-" + value,
                }),
            });

        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { s_originSamples.BaseSchema.Id },
                    samples = keys.Select(value => new
                    {
                        type = "WORK",
                        value = count - 1 - value,
                    }),
                }),
            s_originSamples);

        var start = GC.GetAllocatedBytesForCurrentThread();
        var result = ScimReplacement.Apply(old, s_originSamples, input);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        var samples = result
            .WritableAttributes
            .GetProperty("samples")
            .EnumerateArray()
            .Select(item => (item
                .GetProperty("value")
                .GetInt32(), item
                .GetProperty("origin")
                .GetString()))
            .ToList();

        return (allocated, samples);
    }
}
