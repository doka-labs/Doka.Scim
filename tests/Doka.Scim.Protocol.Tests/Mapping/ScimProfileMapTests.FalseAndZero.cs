using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Mapping;
using Doka.Scim.Protocol.Patch;
using JetBrains.Annotations;

namespace Doka.Scim.Protocol.Tests.Mapping;

public sealed partial class ScimProfileMapTests
{
    private static readonly ScimResourceTypeDefinition s_badge = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition("visitor", ScimAttributeType.Boolean),
                new ScimAttributeDefinition("floor", ScimAttributeType.WholeNumber),
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
            ]));

    [Fact]
    public void Apply_ConvertedFalseAndZero_AssignsThemInsteadOfAnAbsentValue()
    {
        // Arrange
        var holder = new BadgeHolder();

        // Act
        BadgeProjection()
            .Apply(holder, default, FalseAndZero(), _ => true);

        // Assert
        Assert.Equal((false, 0), (holder.Visitor, holder.Floor));
    }

    [Fact]
    public void Apply_PatchOmitsTheConvertedAttributes_KeepsFalseAndZero()
    {
        // Arrange
        var before = FalseAndZero();
        var after = PatchBadge(before, """{"op":"replace","path":"label","value":"changed"}""");
        var holder = new BadgeHolder
        {
            Visitor = false,
            Floor = 0,
        };

        // Act
        BadgeProjection()
            .Apply(holder, before, after, _ => true);

        // Assert
        Assert.Equal((false, 0), (holder.Visitor, holder.Floor));
    }

    [Fact]
    public void Apply_PatchRemovesTheConvertedAttributes_ClearsTheTargets()
    {
        // Arrange
        var before = FalseAndZero();
        var after = PatchBadge(before, """{"op":"remove","path":"visitor"},{"op":"remove","path":"floor"}""");
        var holder = new BadgeHolder
        {
            Visitor = false,
            Floor = 0,
        };

        // Act
        BadgeProjection()
            .Apply(holder, before, after, _ => true);

        // Assert
        Assert.Equal((null, null), (holder.Visitor, holder.Floor));
    }

    private static JsonElement FalseAndZero() => JsonElement.Parse(
        """{"schemas":["urn:example:badge"],"visitor":false,"floor":0,"label":"first"}""");

    private static JsonElement PatchBadge(
        JsonElement current,
        string operations
    ) => ScimPatchApplicator.Apply(
            current,
            s_badge,
            ScimPatchParser.Parse(
                Encoding.UTF8.GetBytes(
                    $$"""
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operations}}]}
                    """),
                s_badge),
            new ScimFilterEvaluator())
        .Resource;

    private static ScimProfileProjection<BadgeHolder> BadgeProjection()
        => new ScimProfileMap<BadgeHolder>(s_badge, "badge", "v1")
            .Convert("visitor", row => row.Visitor, value => value.GetBoolean())
            .Convert("floor", row => row.Floor, value => value.GetInt32())
            .Compile();

    // WHY: The profile map assigns the members through the expressions the cases register.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BadgeHolder
    {
        public bool? Visitor { get; set; }
        public int? Floor { get; set; }
    }
}
