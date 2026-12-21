using System.Linq;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimReplacementTests
{
    private const string TwoWorkSerials = """[{"type":"work","serial":"A"},{"type":"work","serial":"B"}]""";

    [Theory]
    [InlineData("A", "B", "one", "two")]
    [InlineData("B", "A", "two", "one")]
    public void Apply_RepeatedTypesWithChangedWritableChildren_RetainTheProtectedChildrenOfEachSerial(
        string first,
        string second,
        string firstIssuer,
        string secondIssuer
    )
    {
        // Arrange
        const string previous = """[{"type":"work","serial":"A","issuer":"one","label":"old"},"""
            + """{"type":"WORK","serial":"B","issuer":"two","label":"old"}]""";

        var next = $$"""[{"type":"work","serial":"{{first}}","label":"new"},{"type":"work","serial":"{{second}}"}]""";

        // Act
        var value = ReplaceBadges(previous, next);

        // Assert
        Assert.Equal(
            firstIssuer,
            value[0]
                .GetProperty("issuer")
                .GetString());

        Assert.Equal(
            secondIssuer,
            value[1]
                .GetProperty("issuer")
                .GetString());

        Assert.Equal(
            "new",
            value[0]
                .GetProperty("label")
                .GetString());

        Assert.False(
            value[1]
                .TryGetProperty("label", out _));
    }

    [Fact]
    public void Apply_EntryWithoutSerialAfterAnExplicitSerial_MatchesTheRemainingUnambiguousOwner()
    {
        // Arrange
        const string next = """[{"type":"work"},{"type":"work","serial":"A"}]""";

        // Act
        var result = ReplaceBadges(TwoWorkSerials, next);

        // Assert
        Assert.Equal(
            "B",
            result[0]
                .GetProperty("serial")
                .GetString());
    }

    [Fact]
    public void Apply_EntryOmittingAProtectedValueOfAnAmbiguousOwner_ThrowsMutability()
    {
        // Arrange
        const string next = """[{"type":"work","label":"new"}]""";

        // Act
        var failure = Record.Exception(() => ReplaceBadges(TwoWorkSerials, next));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("mutability", error.ScimType);
    }

    [Fact]
    public void Apply_SubmittedReadOnlyValueAmongOtherwiseEquivalentOwners_ThrowsMutability()
    {
        // Arrange
        const string previous =
            """[{"type":"work","serial":"A","issuer":"one"},{"type":"work","serial":"A","issuer":"two"}]""";

        const string next = """[{"type":"work","serial":"A","issuer":"two"}]""";

        // Act
        var failure = Record.Exception(() => ReplaceBadges(previous, next));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal("mutability", error.ScimType);
    }

    [Fact]
    public void Apply_IndistinguishablePublicDuplicates_KeepsBothEntries()
    {
        // Arrange
        const string items = """[{"type":"work","serial":"A"},{"type":"work","serial":"A"}]""";

        // Act
        var result = ReplaceBadges(items, items);

        // Assert
        Assert.Equal(2, result.GetArrayLength());
    }

    [Fact]
    public void Apply_LargeReorderedCohortSharingOneType_PreservesEveryOwner()
    {
        // Arrange
        const int count = 10000;
        var source = Enumerable
            .Range(0, count)
            .Select(i => new
            {
                type = "work",
                serial = "S" + i,
                issuer = "issuer-" + i,
            });

        var replacement = Enumerable
            .Range(0, count)
            .Reverse()
            .Select(i => new
            {
                type = "WORK",
                serial = "S" + i,
                label = "Updated",
            });

        // Act
        var result = ReplaceBadges(JsonSerializer.Serialize(source), JsonSerializer.Serialize(replacement));

        // Assert
        Assert.Equal(count, result.GetArrayLength());
        Assert.Equal(
            Enumerable
                .Range(0, count)
                .Reverse()
                .Select(index => "issuer-" + index),
            result
                .EnumerateArray()
                .Select(item => item
                    .GetProperty("issuer")
                    .GetString()));

        Assert.Equal(
            Enumerable
                .Range(0, count)
                .Reverse()
                .Select(index => "S" + index),
            result
                .EnumerateArray()
                .Select(item => item
                    .GetProperty("serial")
                    .GetString()));

        Assert.All(
            result.EnumerateArray(),
            item => Assert.Equal(
                "Updated",
                item
                    .GetProperty("label")
                    .GetString()));
    }

    [Fact]
    public void Apply_MoreIdenticalPublicOccurrencesThanPreviouslyExisted_KeepsEveryOccurrence()
    {
        // Arrange
        const string next = """[{"type":"work","serial":"A"},{"type":"work","serial":"A"}]""";

        // Act
        var result = ReplaceBadges(TwoWorkSerials, next);

        // Assert
        Assert.All(
            result.EnumerateArray(),
            item => Assert.Equal(
                "A",
                item
                    .GetProperty("serial")
                    .GetString()));
    }

    [Fact]
    public void Apply_ServerValueOwedToOneOfTwoIndistinguishableNewOwners_ThrowsMutability()
    {
        // Arrange
        const string previous = """[{"type":"work","serial":"A","issuer":"one"}]""";
        const string next =
            """[{"type":"work","serial":"A","label":"candidate1"},{"type":"work","serial":"A","label":"candidate2"}]""";

        // Act
        var failure = Record.Exception(() => ReplaceBadges(previous, next));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal("mutability", error.ScimType);
    }

    private static JsonElement ReplaceBadges(
        string before,
        string after
    )
    {
        using var prior = JsonDocument.Parse("""{"badges":""" + before + "}");
        var input = ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes("""{"schemas":["urn:example:badges"],"badges":""" + after + "}"),
            s_badges);

        return ScimReplacement
            .Apply(prior.RootElement, s_badges, input)
            .WritableAttributes
            .GetProperty("badges");
    }
}
