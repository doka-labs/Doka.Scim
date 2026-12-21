using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationMemberRemovalTests
{
    [Fact]
    public void Full_RemovalOfALargeTarget_ReturnsAPatch()
    {
        // Arrange
        var scope = PlainScope();
        var (_, _, state) = Large();

        // Act
        var full = state.Full(Change(scope), scope, OpenProjection(), _ => true);

        // Assert
        Assert.NotNull(full);
    }

    [Fact]
    public void ParseElement_FullOfALargeTargetRemoval_ReturnsTwoOperationsUnderTheOrdinaryLimits()
    {
        // Arrange
        var full = JsonSerializer.SerializeToElement(LargeFull());

        // Act
        var normal = ScimPatchParser.ParseElement(full, ScimIdentityResourceTypes.Group);

        // Assert
        Assert.Equal(2, normal.Length);
    }

    [Fact]
    public void Apply_FullOfALargeTargetRemoval_ReproducesTheStoredResource()
    {
        // Arrange
        var (before, after, _) = Large();
        var normal = ScimPatchParser.ParseElement(
            JsonSerializer.SerializeToElement(LargeFull()),
            ScimIdentityResourceTypes.Group);

        // Act
        var replayed = ScimPatchApplicator.Apply(
                before,
                ScimIdentityResourceTypes.Group,
                normal,
                new ScimFilterEvaluator())
            .Resource;

        // Assert
        Assert.True(JsonElement.DeepEquals(after, replayed));
    }

    private static (JsonElement Before, JsonElement After, ScimPublicationState State) Large()
    {
        var type = ScimIdentityResourceTypes.Group;
        var ids = Enumerable
            .Range(0, 105)
            .Select(number => $"item-{number}")
            .Append("quoted\"id\\end")
            .ToArray();

        var before = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "g",
                displayName = "team",
                members = ids
                    .Append("kept")
                    .Select(value => new { value })
                    .ToArray(),
            });

        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "Remove",
                        path = "members",
                        value = ids
                            .Select(value => new { value })
                            .ToArray(),
                    },
                },
            });

        var request = ScimPatchParser.Parse(body, type, ScimCompatibilityProfile.Entra);
        var after = ScimPatchApplicator.Apply(before, type, request, new ScimFilterEvaluator())
            .Resource;

        return (before, after, State(before, after, request));
    }

    private static JsonObject LargeFull()
    {
        var scope = PlainScope();

        return Representable(
            Large()
                .State
                .Full(Change(scope), scope, OpenProjection(), _ => true));
    }
}
