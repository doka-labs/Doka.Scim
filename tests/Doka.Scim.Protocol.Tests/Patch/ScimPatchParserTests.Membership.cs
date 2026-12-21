using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchParserTests
{
    private static readonly string[] s_members = ["A", "B", "C", "a"];

    [Fact]
    public void ParseElement_EntraRemoveListingOneMember_SelectsOnlyThatMember()
    {
        // Arrange
        const string operation = """{"op":"Remove","path":"members","value":[{"$ref":null,"value":"A"}]}""";

        // Act
        var operations = Parse(operation, ScimIdentityResourceTypes.Group, ScimCompatibilityProfile.Entra);

        // Assert
        var parsed = Assert.Single(operations);
        Assert.Equal(ScimPatchAction.RemoveMembersById, parsed.Action);
        Assert.Equal(
            ["A"],
            parsed
                .MemberIds
                .AsSpan()
                .ToArray());

        var remaining = s_members.Except(parsed.MemberIds, StringComparer.Ordinal);
        Assert.Equal(["B", "C", "a"], remaining);
    }

    [Theory]
    [InlineData("null", ScimCompatibilityProfile.Entra)]
    [InlineData("[]", ScimCompatibilityProfile.Entra)]
    [InlineData("false", ScimCompatibilityProfile.Entra)]
    [InlineData("{}", ScimCompatibilityProfile.Entra)]
    [InlineData("[{}]", ScimCompatibilityProfile.Entra)]
    [InlineData("[{\"value\":\"\"}]", ScimCompatibilityProfile.Entra)]
    [InlineData("[{\"value\":\"A\",\"$ref\":\"/Users/B\"}]", ScimCompatibilityProfile.Entra)]
    public void ParseElement_EntraMemberRemovalWithAPresentInvalidValue_ThrowsInvalidValue(
        string value,
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"members","value":{{value}}}""";

        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.Group, profile));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Theory]
    [InlineData("null", ScimCompatibilityProfile.Default)]
    [InlineData("[{\"value\":\"A\"}]", ScimCompatibilityProfile.Default)]
    [InlineData("[{\"value\":\"A\"}]", ScimCompatibilityProfile.Okta)]
    [InlineData("{}", ScimCompatibilityProfile.Okta)]
    public void ParseElement_UnfilteredMemberRemovalWithAValueOutsideEntra_IgnoresTheValueAndRemovesAllMembers(
        string value,
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"members","value":{{value}}}""";

        // Act
        var parsed = Assert.Single(Parse(operation, ScimIdentityResourceTypes.Group, profile));

        // Assert
        Assert.Equal(ScimPatchAction.Remove, parsed.Action);
        Assert.True(parsed.MemberIds.IsDefaultOrEmpty);
    }

    [Fact]
    public void ParseElement_UnfilteredAndFilteredMemberRemoval_KeepsTheirDistinctTargets()
    {
        // Arrange
        const string operations = """
            {"op":"remove","path":"members"}, {"op":"REMOVE","path":"members[value eq \"A\"]"}
            """;

        // Act
        var parsed = Parse(operations, ScimIdentityResourceTypes.Group);

        // Assert
        Assert.All(parsed, operation => Assert.Equal(ScimPatchAction.Remove, operation.Action));
        Assert.Null(
            parsed[0]
                .Assignments[0].Path
                .Selector);

        Assert.IsType<ScimAttributeFilter>(
            parsed[1]
                .Assignments[0].Path
                .Selector);
    }

    [Fact]
    public void ParseElement_NullValueOnAnExtensionAttributeNamedMembers_ParsesAsAnOrdinaryRemove()
    {
        // Arrange
        var ext = new ScimSchemaDefinition(
            "urn:example:custom",
            "Custom",
            [new ScimAttributeDefinition("members", ScimAttributeType.Text)]);

        var group = new ScimResourceTypeDefinition(
            "Group",
            "/Groups",
            ScimIdentitySchemas.Group,
            [new ScimSchemaExtension(ext, false)]);

        // Act
        var parsed = Parse("""{"op":"Remove","path":"urn:example:custom:members","value":null}""", group);

        // Assert
        var op = Assert.Single(parsed);
        Assert.Equal(ScimPatchAction.Remove, op.Action);
        Assert.Equal(ext.Id, op.Assignments[0].Path.SchemaId);
    }

    [Fact]
    public void ParseElement_BulkSubrequestAboveTheOperationLimit_ThrowsWithoutScimType()
    {
        // Arrange
        var data = BulkPatchData();

        // Act
        var error = Record.Exception(() => ScimPatchParser.ParseElement(
            data,
            ScimIdentityResourceTypes.Group,
            maximumOperations: 1));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(rejection.ScimType);
    }

    private static JsonElement BulkPatchData()
    {
        using var bulk = JsonDocument.Parse(
            """
            {"Operations":[{"method":"PATCH","path":"/Groups/a","data":{
                "schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                "Operations":[{"op":"remove","path":"members"},{"op":"remove","path":"members","value":null}]
            }}]}
            """);

        return bulk
            .RootElement
            .GetProperty("Operations")[0]
            .GetProperty("data")
            .Clone();
    }
}
