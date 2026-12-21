using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimServerKeyReplacementTests
{
    private const string TwoWorkRoutes =
        """[{"label":"A","type":"work","value":"1"},{"label":"B","type":"work","value":"2"}]""";

    [Theory]
    [InlineData(false, "type")]
    [InlineData(true, "type")]
    [InlineData(false, "value")]
    [InlineData(true, "value")]
    public void Replace_ReorderedEntriesWithTheRemainingWritableKey_KeepEachOwnersServerKey(
        bool patch,
        string serverKey
    )
    {
        // Arrange
        var visibleKey = VisibleKey(serverKey);
        var type = Type(serverKey);
        var before = $$"""[{"{{visibleKey}}":"West","{{serverKey}}":"server-A"},"""
            + $$"""{"{{visibleKey}}":"East","{{serverKey}}":"server-B"}]""";

        var after =
            $$"""[{"{{visibleKey}}":"EAST","label":"changed"},{"{{visibleKey}}":"New"},{"{{visibleKey}}":"west"}]""";

        // Act
        var list = Replace(type, patch, before, after);

        // Assert
        Assert.Equal(
            "server-B",
            list[0]
                .GetProperty(serverKey)
                .GetString());

        Assert.False(
            list[1]
                .TryGetProperty(serverKey, out _));

        Assert.Equal(
            "server-A",
            list[2]
                .GetProperty(serverKey)
                .GetString());
    }

    [Theory]
    [InlineData("type")]
    [InlineData("value")]
    public void Replace_EchoedServerKeyAmongMatchingWritableKeys_ThrowsMutabilityWithoutEchoingTheKey(
        string serverKey
    )
    {
        // Arrange
        var visibleKey = VisibleKey(serverKey);
        var before = $$"""[{"{{visibleKey}}":"West","{{serverKey}}":"server-A"},"""
            + $$"""{"{{visibleKey}}":"WEST","{{serverKey}}":"server-B"}]""";

        var input = $$"""[{"{{visibleKey}}":"west","{{serverKey}}":"server-B"}]""";

        // Act
        var failure = Record.Exception(() => Replace(Type(serverKey), false, before, input));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal((400, "mutability"), (error.Status, error.ScimType));
        Assert.DoesNotContain("server-B", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replace_PublicIdentityMatchingOneEntryOfAllServerManagedKeys_RetainsThatEntrysKeys(
        bool patch
    )
    {
        // Arrange
        var type = Type("both");

        // Act
        var list = Replace(type, patch, TwoWorkRoutes, """[{"label":"b"}]""");

        // Assert
        Assert.Equal(
            "2",
            list[0]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replace_PublicIdentityMatchingNoEntryOfAllServerManagedKeys_AddsAnEntryWithoutServerKeys(
        bool patch
    )
    {
        // Arrange
        var type = Type("both");

        // Act
        var added = Replace(type, patch, TwoWorkRoutes, """[{"label":"C"}]""");

        // Assert
        Assert.False(
            added[0]
                .TryGetProperty("value", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replace_PublicIdentityMatchingTwoEntriesOfAllServerManagedKeys_ThrowsMutability(
        bool patch
    )
    {
        // Arrange
        var type = Type("both");
        const string ambiguous =
            """[{"label":"A","type":"work","value":"1"},{"label":"A","type":"work","value":"2"}]""";

        // Act
        var failure = Record.Exception(() => Replace(type, patch, ambiguous, """[{"label":"A"}]"""));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal((400, "mutability"), (error.Status, error.ScimType));
    }

    private static string VisibleKey(
        string serverKey
    ) => serverKey == "value"
        ? "type"
        : "value";

    private static ScimResourceTypeDefinition Type(
        string serverKey
    ) => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:Asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition(
                            "type",
                            ScimAttributeType.Text,
                            mutability: serverKey is "type" or "both"
                                ? ScimMutability.ReadOnly
                                : ScimMutability.ReadWrite),
                        new ScimAttributeDefinition(
                            "value",
                            ScimAttributeType.Text,
                            mutability: serverKey is "value" or "both"
                                ? ScimMutability.ReadOnly
                                : ScimMutability.ReadWrite),
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    ]),
            ]));

    private static JsonElement Replace(
        ScimResourceTypeDefinition type,
        bool patch,
        string before,
        string after
    )
    {
        using var prior = JsonDocument.Parse($$"""{"schemas":["{{type.BaseSchema.Id}}"],"routes":{{before}}}""");
        if (patch)
        {
            using var json = JsonDocument.Parse(
                $$"""{"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":["""
                + $$"""{"op":"replace","path":"routes","value":{{after}}}]}""");

            return ScimPatchApplicator
                .Apply(
                    prior.RootElement,
                    type,
                    ScimPatchParser.ParseElement(json.RootElement, type),
                    new ScimFilterEvaluator())
                .Resource
                .GetProperty("routes");
        }

        var input = ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes($$"""{"schemas":["{{type.BaseSchema.Id}}"],"routes":{{after}}}"""),
            type);

        return ScimReplacement
            .Apply(prior.RootElement, type, input)
            .WritableAttributes
            .GetProperty("routes");
    }
}
