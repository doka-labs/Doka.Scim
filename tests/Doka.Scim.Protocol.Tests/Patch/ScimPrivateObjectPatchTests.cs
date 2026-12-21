using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed class ScimPrivateObjectPatchTests
{
    private const string PrivateSecretPointer = "/urn:example:private/secret";

    private static readonly ScimResourceTypeDefinition s_type = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition(
                    "material",
                    ScimAttributeType.Complex,
                    returned: ScimReturned.Never,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("issuer", ScimAttributeType.Text, required: true),
                        new ScimAttributeDefinition(
                            "label",
                            ScimAttributeType.Text,
                            required: true,
                            mutability: ScimMutability.WriteOnly,
                            returned: ScimReturned.Never),
                    ]),
            ]));

    private static readonly ScimResourceTypeDefinition s_extended = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition("urn:example:badge", "Badge", []),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    "urn:example:private",
                    "Private",
                    [
                        new ScimAttributeDefinition(
                            "secret",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.WriteOnly,
                            returned: ScimReturned.Never),
                    ]),
                false),
        ]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_SchemasReplacementWithdrawingAnExtensionWithAnAssignedPrivateValue_ThrowsBadRequest(
        bool hasContainer
    )
    {
        // Arrange
        var snapshot = ExtendedSnapshot(hasContainer);
        var operations = WithdrawExtension();

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            snapshot,
            s_extended,
            operations,
            new ScimFilterEvaluator(),
            path => path == PrivateSecretPointer));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_SchemasReplacementWithdrawingAnExtensionWithoutAnAssignedPrivateValue_RemovesTheExtension(
        bool hasContainer
    )
    {
        // Arrange
        var snapshot = ExtendedSnapshot(hasContainer);
        var operations = WithdrawExtension();

        // Act
        var patch = ScimPatchApplicator.Apply(snapshot, s_extended, operations, new ScimFilterEvaluator(), _ => false);

        // Assert
        var result = patch.Resource;
        Assert.False(result.TryGetProperty("urn:example:private", out _));
        Assert.Equal(
            1,
            result
                .GetProperty("schemas")
                .GetArrayLength());
    }

    [Fact]
    public void Apply_RequiredPrivateChildrenInOneOperation_StoresOneMergedPrivateObject()
    {
        // Arrange
        const string together = """{"op":"add","value":{"material.issuer":"sample","material.label":"fixture"}}""";

        // Act
        var patch = Apply(together, false);

        // Assert
        Assert.False(patch.Resource.TryGetProperty("material", out _));
        var assignment = Assert.Single(patch.GetWriteOnlyValues());
        Assert.Equal("/material", assignment.Path);
        Assert.True(assignment.MergedPrivateObject);
        Assert.Equal(
            "sample",
            assignment
                .GetValue()
                .GetProperty("issuer")
                .GetString());

        Assert.Equal(
            "fixture",
            assignment
                .GetValue()
                .GetProperty("label")
                .GetString());
    }

    [Fact]
    public void Apply_RequiredPrivateChildrenInTwoOperations_ThrowsBadRequest()
    {
        // Arrange
        const string partial = """{"op":"add","path":"material.issuer","value":"sample"}""";
        const string second = """{"op":"add","path":"material.label","value":"fixture"}""";

        // Act
        var error = Record.Exception(() => Apply(partial + "," + second, false));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
    }

    [Fact]
    public void Apply_ChildReplacementInAnExistingPrivateObjectWithoutItsValues_ThrowsServiceUnavailable()
    {
        // Arrange
        const string replace = """{"op":"replace","path":"material.label","value":"new-label"}""";

        // Act
        var error = Record.Exception(() => Apply(replace, true));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, rejection.Status);
    }

    private static JsonElement ExtendedSnapshot(
        bool hasContainer
    )
    {
        using var snapshot = JsonDocument.Parse(
            hasContainer
                ? """{"schemas":["urn:example:badge","urn:example:private"],"urn:example:private":{}}"""
                : """{"schemas":["urn:example:badge","urn:example:private"]}""");

        return snapshot.RootElement.Clone();
    }

    private static ImmutableArray<ScimPatchOperation> WithdrawExtension() => ScimPatchParser.Parse(
        """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"schemas",
            "value":["urn:example:badge"]}]}
            """u8.ToArray(),
        s_extended);

    private static ScimPatchResult Apply(
        string ops,
        bool exists
    )
    {
        var request = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""" + ops + "]}";
        using var current = JsonDocument.Parse("""{"schemas":["urn:example:badge"]}""");

        return ScimPatchApplicator.Apply(
            current.RootElement,
            s_type,
            ScimPatchParser.Parse(Encoding.UTF8.GetBytes(request), s_type),
            new ScimFilterEvaluator(),
            _ => exists);
    }
}
