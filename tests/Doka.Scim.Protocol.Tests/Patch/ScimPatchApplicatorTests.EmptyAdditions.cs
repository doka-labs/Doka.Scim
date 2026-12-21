using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string AssignedLists =
        """{"schemas":["urn:example:asset"],"tags":["keep"],"fixed":["established"]}""";

    private static readonly ScimResourceTypeDefinition s_lists = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true, required: true),
                new ScimAttributeDefinition(
                    "keys",
                    ScimAttributeType.Text,
                    multiValued: true,
                    required: true,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never),
                new ScimAttributeDefinition(
                    "fixed",
                    ScimAttributeType.Text,
                    multiValued: true,
                    mutability: ScimMutability.Immutable),
                new ScimAttributeDefinition(
                    "locked",
                    ScimAttributeType.Text,
                    multiValued: true,
                    mutability: ScimMutability.ReadOnly),
            ]));

    [Theory]
    [InlineData("""{"op":"add","path":"members","value":null}""")]
    [InlineData("""{"op":"add","value":{"members":null}}""")]
    [InlineData("""{"op":"add","path":"members","value":[]}""")]
    [InlineData("""{"op":"add","value":{"members":[]}}""")]
    public void Apply_EmptyAdditionToAnAssignedWholeList_LeavesTheListUnchanged(
        string operation
    )
    {
        // Act
        var result = Apply(Group, ScimIdentityResourceTypes.Group, operation);

        // Assert
        Assert.False(result.Changed);
        Assert.Equal(
            4,
            result
                .Resource
                .GetProperty("members")
                .GetArrayLength());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public void Apply_EmptyAdditionToAssignedRequiredPrivateAndImmutableLists_ChangesNothing(
        string empty
    )
    {
        // Arrange
        var state = Element(AssignedLists);
        var operations = Parse(s_lists, EmptyAdditionToEveryList(empty));

        // Act
        var unchanged = ScimPatchApplicator.Apply(
            state,
            s_lists,
            operations,
            new ScimFilterEvaluator(),
            path => path == "/keys");

        // Assert
        Assert.False(unchanged.Changed);
        Assert.True(JsonElement.DeepEquals(state, unchanged.Resource));
        Assert.Empty(unchanged.GetWriteOnlyValues());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public void Apply_EmptyAdditionToAPrivateListWithoutWritePermission_ThrowsForbidden(
        string empty
    )
    {
        // Arrange
        var state = Element(AssignedLists);
        var operations = Parse(s_lists, EmptyAdditionToEveryList(empty));

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            state,
            s_lists,
            operations,
            new ScimFilterEvaluator(),
            path => path == "/keys",
            canWritePrivateField: (_, path) => path != "keys"));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, denied.Status);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public void Apply_EmptyAdditionToAnUnassignedRequiredPrivateList_ThrowsScimProtocolException(
        string empty
    )
    {
        // Arrange
        var state = Element(AssignedLists);
        var operations = Parse(s_lists, EmptyAdditionToEveryList(empty));

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            state,
            s_lists,
            operations,
            new ScimFilterEvaluator(),
            _ => false));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public void Apply_EmptyAdditionToAReadOnlyList_ThrowsMutability(
        string empty
    )
    {
        // Arrange
        var state = Element(AssignedLists);
        var operations = Parse(s_lists, $$$"""{"op":"add","path":"locked","value":{{{empty}}}}""");

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            state,
            s_lists,
            operations,
            new ScimFilterEvaluator(),
            _ => true));

        // Assert
        var readOnly = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", readOnly.ScimType);
    }

    private static string EmptyAdditionToEveryList(
        string empty
    ) => $$$"""{"op":"add","value":{"tags":{{{empty}}},"keys":{{{empty}}},"fixed":{{{empty}}}}}""";
}
