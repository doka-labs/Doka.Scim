using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimJsonDuplicateResolutionTests
{
    private static readonly ScimResourceTypeDefinition s_type = new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:Entry",
            "Entry",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition(
                    "parts",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes: [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
            ]),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    "urn:example:Extra",
                    "Extra",
                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                false),
        ]);

    private static readonly string[] s_parts = ["one", "two"];

    private static readonly ScimResourceTypeDefinition[] s_types = [s_type];

    [Fact]
    public void Resolve_SelectorExceedingTheEffectiveConditionLimit_LeavesTheDocumentUnchanged()
    {
        // Arrange
        var utf8 = SelectorPatch();

        // Act
        var effective = ResolveSelectorPatch(utf8, new ScimFilterLimits(maximumConditions: 100), out var removed);

        // Assert
        Assert.Equal(0, removed);
        Assert.Equal(utf8, effective.ToArray());
    }

    [Fact]
    public void Resolve_SelectorWithinTheEffectiveConditionLimit_RemovesTheDuplicate()
    {
        // Arrange
        var utf8 = SelectorPatch();

        // Act
        ResolveSelectorPatch(utf8, new ScimFilterLimits(maximumConditions: 101), out var removed);

        // Assert
        Assert.Equal(1, removed);
    }

    [Fact]
    public void Parse_PatchResolvedWithinTheEffectiveConditionLimit_KeepsTheLastDuplicate()
    {
        // Arrange
        var limits = new ScimFilterLimits(maximumConditions: 101);
        var effective = ResolveSelectorPatch(SelectorPatch(), limits, out _);

        // Act
        var operations = ScimPatchParser.Parse(effective, s_type, limits: limits);

        // Assert
        var operation = Assert.Single(operations);
        Assert.Equal(
            "last",
            Assert
                .Single(operation.Assignments)
                .Value[0]
                .GetProperty("label")
                .GetString());
    }

    [Fact]
    public void Resolve_ChoicesForArrayObjectsSchemaAndRawProperties_RemovesOnlyTheChosenDuplicates()
    {
        // Arrange
        var utf8 = MixedIdentityResource();

        // Act
        var effective = ResolveMixedIdentityResource(utf8, out var count);

        // Assert
        Assert.Equal(3, count);
        using var raw = JsonDocument.Parse(effective);
        Assert.Equal(
            2,
            raw
                .RootElement
                .GetProperty("urn:example:extra")
                .EnumerateObject()
                .Count());

        Assert.Equal(
            3,
            raw
                .RootElement
                .GetProperty("unknown")
                .EnumerateObject()
                .Count());
    }

    [Fact]
    public void Parse_ResourceResolvedPerArrayObjectAndSchema_KeepsTheChosenValues()
    {
        // Arrange
        var effective = ResolveMixedIdentityResource(MixedIdentityResource(), out _);

        // Act
        var input = ScimResourceInputValidator.Parse(effective, s_type)
            .WritableAttributes;

        // Assert
        Assert.Equal(
            "base",
            input
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            "extension",
            input
                .GetProperty("urn:example:Extra")
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            s_parts,
            input
                .GetProperty("parts")
                .EnumerateArray()
                .Select(p => p
                    .GetProperty("label")
                    .GetString()));
    }

    [Fact]
    public void Resolve_PathlessPatchAliasesOfOneQualifiedDestination_KeepsOnlyTheLastAlias()
    {
        // Arrange
        var utf8 = AliasedPatch();

        // Act
        var effective = ResolveAliasedPatch(utf8, out var count);

        // Assert
        Assert.Equal(1, count);
        using var root = JsonDocument.Parse(effective);
        var value = root
            .RootElement
            .GetProperty("Operations")[0]
            .GetProperty("value");

        Assert.Equal(
            "last",
            value
                .GetProperty("urn:example:Entry:LABEL")
                .GetString());

        Assert.False(value.TryGetProperty("label", out _));
    }

    [Fact]
    public void Resolve_PathlessPatchNamingAnUnknownAttributeTwice_LeavesTheDocumentUnchanged()
    {
        // Arrange
        var utf8 = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","value":
            {"unknown":"first","unknown":"last"}}]}
            """u8.ToArray();

        // Act
        var effective = ResolveAliasedPatch(utf8, out var count);

        // Assert
        Assert.Equal(0, count);
        Assert.Equal(utf8, effective.ToArray());
    }

    [Fact]
    public void Parse_PathlessPatchResolvedAcrossAliases_YieldsOneOperationWithTwoAssignments()
    {
        // Arrange
        var effective = ResolveAliasedPatch(AliasedPatch(), out _);

        // Act
        var operations = ScimPatchParser.Parse(effective, s_type);

        // Assert
        var operation = Assert.Single(operations);
        Assert.Equal(2, operation.Assignments.Length);
    }

    [Fact]
    public void Resolve_BulkWithAnInvalidAndAValidTarget_AppliesTheResourceAgreementOnlyToTheValidTarget()
    {
        // Arrange
        var utf8 = ("""{"Operations":[{"method":"PUT","path":"/Entries/a b","data":{"label":"one","label":"two"}},"""u8
            + """{"method":"PUT","path":"/Entries/a%20b","data":{"label":"one","label":"two"}}]}"""u8).ToArray();

        var paths = new Dictionary<string, ScimDuplicateChoice>
        {
            ["/Operations/*/data/PUT/Entries/label"] = ScimDuplicateChoice.Last,
        };

        // Act
        var effective = ScimJsonDuplicateResolution.Resolve(
            utf8,
            64,
            "POST",
            "/Bulk",
            s_types,
            paths,
            2,
            out var removed);

        // Assert
        Assert.Equal(1, removed);
        using var document = JsonDocument.Parse(effective);
        var parts = document.RootElement.GetProperty("Operations");
        Assert.Equal(
            2,
            parts[0]
                .GetProperty("data")
                .EnumerateObject()
                .Count());

        Assert.Equal(
            "two",
            parts[1]
                .GetProperty("data")
                .GetProperty("label")
                .GetString());
    }

    private static byte[] SelectorPatch()
    {
        var path = "parts[" + string.Join(" or ", Enumerable.Repeat("label pr", 101)) + "]";

        return Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"""
            + JsonSerializer.Serialize(path)
            + ""","value":[{"label":"first","label":"last"}]}]}""");
    }

    private static ReadOnlyMemory<byte> ResolveSelectorPatch(
        byte[] utf8,
        ScimFilterLimits limits,
        out int removed
    )
    {
        var paths = new Dictionary<string, ScimDuplicateChoice>
        {
            ["/Operations/*/value/urn:example:Entry:parts/*/label"] = ScimDuplicateChoice.Last,
        };

        return ScimJsonDuplicateResolution.Resolve(
            utf8,
            64,
            "PATCH",
            "/Entries/{id}",
            s_types,
            paths,
            0,
            out removed,
            null,
            100,
            limits);
    }

    // WHY: The UTF-8 literal stays an explicit materialization instead of a spread.
    // ReSharper disable UseCollectionExpression
    private static byte[] MixedIdentityResource() => """
        {"schemas":["urn:example:Entry","urn:example:Extra"],"label":"base","parts":[{"LABEL":"ignored",
        "l\u0061bel":"one"},{"label":"two"}],
        "urn:example:Extra":{"Label":"extension","LABEL":"ignored"},"urn:example:extra":{"Label":"other",
        "label":"different"},
        "unknown":{"Label":1,"label":2,"x":1,"\u0078":2}}
        """u8.ToArray();

    // ReSharper restore UseCollectionExpression

    private static ReadOnlyMemory<byte> ResolveMixedIdentityResource(
        byte[] utf8,
        out int count
    )
    {
        var paths = new Dictionary<string, ScimDuplicateChoice>
        {
            ["/parts/*/label"] = ScimDuplicateChoice.Last,
            ["/urn:example:Extra/label"] = ScimDuplicateChoice.First,
            ["/UNKNOWN/x"] = ScimDuplicateChoice.Last,
        };

        return ScimJsonDuplicateResolution.Resolve(
            utf8,
            64,
            "POST",
            "/Entries",
            s_types,
            paths,
            0,
            out count);
    }

    // WHY: The UTF-8 literal stays an explicit materialization instead of a spread.
    // ReSharper disable UseCollectionExpression
    private static byte[] AliasedPatch() => """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","value":
        {"label":"first","urn:example:Entry:LABEL":"last","urn:example:Extra":{"label":"separate"}}}]}
        """u8.ToArray();

    // ReSharper restore UseCollectionExpression

    private static ReadOnlyMemory<byte> ResolveAliasedPatch(
        byte[] utf8,
        out int count
    )
    {
        var paths = new Dictionary<string, ScimDuplicateChoice>
        {
            ["/Operations/*/value/urn:example:Entry:label"] = ScimDuplicateChoice.Last,
        };

        return ScimJsonDuplicateResolution.Resolve(
            utf8,
            64,
            "PATCH",
            "/Entries/{id}",
            s_types,
            paths,
            0,
            out count);
    }
}
