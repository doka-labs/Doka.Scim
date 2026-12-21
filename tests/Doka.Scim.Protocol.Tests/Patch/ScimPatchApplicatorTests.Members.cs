using System.Linq;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string DirectorySchema = "urn:example:directory";

    private const string SameValueEntries = """[{"type":"User","value":"A"},{"type":"Group","value":"A"}]""";

    private const string ReferenceOnlyGroup = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Team",
         "members":[{"$ref":"https://unit.example/scim/Users/A","display":"Original"},{"value":"B"}]}
        """;

    private static readonly ScimResourceTypeDefinition s_immutableMembers = new(
        "Group",
        "/Groups",
        new ScimSchemaDefinition(
            ScimIdentitySchemas.Group.Id,
            "Group",
            [
                new ScimAttributeDefinition("displayName", ScimAttributeType.Text, required: true),
                new ScimAttributeDefinition(
                    "members",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    mutability: ScimMutability.Immutable,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition("display", ScimAttributeType.Text),
                    ]),
            ]));

    [Theory]
    [InlineData(ScimCompatibilityProfile.Entra, """{"op":"Remove","path":"members","value":[{"value":"A"}]}""")]
    [InlineData(ScimCompatibilityProfile.Default, """{"op":"remove","path":"members[value eq \"A\"]"}""")]
    public void Apply_RemovalMatchingAMemberOfAnImmutableList_ThrowsMutability(
        ScimCompatibilityProfile profile,
        string match
    )
    {
        // Act
        var error = Record.Exception(() => Apply(Group, s_immutableMembers, match, profile));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Entra, """{"op":"Remove","path":"members","value":[{"value":"absent"}]}""")]
    [InlineData(ScimCompatibilityProfile.Default, """{"op":"remove","path":"members[value eq \"absent\"]"}""")]
    public void Apply_RemovalMatchingNoMemberOfAnImmutableList_ReportsNoChange(
        ScimCompatibilityProfile profile,
        string miss
    )
    {
        // Act
        var result = Apply(Group, s_immutableMembers, miss, profile);

        // Assert
        Assert.False(result.Changed);
    }

    [Fact]
    public void Apply_EntraRemoveListingOneMember_RemovesOnlyTheExactIdentifier()
    {
        // Arrange
        const string operation = """{"op":"Remove","path":"members","value":[{"value":"A","$ref":null}]}""";

        // Act
        var result = Apply(Group, ScimIdentityResourceTypes.Group, operation, ScimCompatibilityProfile.Entra);

        // Assert
        Assert.True(result.Changed);
        Assert.Equal(
            ["B", "C", "a"],
            result
                .Resource
                .GetProperty("members")
                .EnumerateArray()
                .Select(e => e
                    .GetProperty("value")
                    .GetString())
                .ToArray());
    }

    [Fact]
    public void Apply_RemoveOfMembersWithoutAValue_RemovesTheWholeList()
    {
        // Arrange
        const string operation = """{"op":"remove","path":"members"}""";

        // Act
        var cleared = Apply(Group, ScimIdentityResourceTypes.Group, operation);

        // Assert
        Assert.False(cleared.Resource.TryGetProperty("members", out _));
    }

    [Theory]
    [InlineData(
        """{"op":"remove","path":"members[display eq \"Original\" or value eq \"C\"]"}""",
        ScimCompatibilityProfile.Default)]
    [InlineData(
        """{"op":"Remove","path":"members","value":[{"value":"C"},{"value":"A"}]}""",
        ScimCompatibilityProfile.Entra)]
    public void Apply_RemovalOfNonadjacentMembers_PreservesTheOrderOfTheRemainingMembers(
        string operation,
        ScimCompatibilityProfile profile
    )
    {
        // Act
        var first = Apply(Group, ScimIdentityResourceTypes.Group, operation, profile);

        // Assert
        Assert.Equal(
            ["B", "a"],
            first
                .Resource
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString())
                .ToArray());
    }

    [Theory]
    [InlineData(
        """{"op":"remove","path":"members[display eq \"Original\" or value eq \"C\"]"}""",
        ScimCompatibilityProfile.Default)]
    [InlineData(
        """{"op":"Remove","path":"members","value":[{"value":"C"},{"value":"A"}]}""",
        ScimCompatibilityProfile.Entra)]
    public void Apply_RemovalOfNonadjacentMembersRepeated_ReportsNoChange(
        string operation,
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var first = Apply(Group, type, operation, profile);

        // Act
        var repeated = ScimPatchApplicator.Apply(
            first.Resource,
            type,
            Parse(type, operation, profile),
            new ScimFilterEvaluator());

        // Assert
        Assert.False(repeated.Changed);
        Assert.True(JsonElement.DeepEquals(first.Resource, repeated.Resource));
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default)]
    [InlineData(ScimCompatibilityProfile.Entra)]
    public void Apply_AddToExtensionMembersReusingTheGroupDescriptor_KeepsSameValuedEntriesOfDistinctType(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var type = DirectoryGroup();

        // Act
        var result = Apply(
            Group,
            type,
            $$"""{"op":"add","path":"urn:example:directory:members","value":{{SameValueEntries}}}""",
            profile);

        // Assert
        Assert.Equal(
            ["User", "Group"],
            result
                .Resource
                .GetProperty(DirectorySchema)
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("type")
                    .GetString()));

        Assert.Equal(
            4,
            result
                .Resource
                .GetProperty("members")
                .GetArrayLength());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default)]
    [InlineData(ScimCompatibilityProfile.Entra)]
    public void Apply_AddOfSameValuedEntriesOfDistinctTypeToCoreMembers_ThrowsScimProtocolException(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var type = DirectoryGroup();

        // Act
        var error = Record.Exception(() => Apply(
            Group,
            type,
            $$"""{"op":"add","path":"members","value":{{SameValueEntries}}}""",
            profile));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Apply_ListReplacementChangingTheDisplayOfAContinuingMember_ThrowsMutability()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"members","value":[{"value":"A","display":"Other"}]}""";

        // Act
        var error = Record.Exception(() => Apply(Group, ScimIdentityResourceTypes.Group, operation));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Fact]
    public void Apply_ListReplacementChangingTheDisplayOfAReferenceOnlyMember_ThrowsMutability()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var current = Element(ReferenceOnlyGroup);
        var replace = Parse(type, """{"op":"replace","path":"members","value":[{"value":"A","display":"Changed"}]}""");

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            current,
            type,
            replace,
            new ScimFilterEvaluator(),
            resolveGroupMemberId: ResolveMemberId));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Fact]
    public void Apply_EntraRemoveOfAReferenceOnlyMemberByItsResolvedId_KeepsOnlyTheOtherMember()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var current = Element(ReferenceOnlyGroup);
        var remove = Parse(
            type,
            """{"op":"Remove","path":"members","value":[{"value":"A"}]}""",
            ScimCompatibilityProfile.Entra);

        // Act
        var result = ScimPatchApplicator.Apply(
            current,
            type,
            remove,
            new ScimFilterEvaluator(),
            resolveGroupMemberId: ResolveMemberId);

        // Assert
        var kept = result.Resource.GetProperty("members");
        Assert.Equal(
            "B",
            Assert
                .Single(kept.EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    private static ScimResourceTypeDefinition DirectoryGroup()
    {
        if (!ScimIdentitySchemas.Group.TryGetAttribute("members", out var members))
        {
            throw new InvalidOperationException("The group schema must define members.");
        }

        return new ScimResourceTypeDefinition(
            "Group",
            "/Groups",
            ScimIdentitySchemas.Group,
            [new ScimSchemaExtension(new ScimSchemaDefinition(DirectorySchema, "Directory", [members]), false)]);
    }

    private static string? ResolveMemberId(
        JsonElement member
    ) => member.TryGetProperty("value", out var id)
        ? id.GetString()
        : member
            .GetProperty("$ref")
            .GetString()
        == "https://unit.example/scim/Users/A"
            ? "A"
            : null;
}
