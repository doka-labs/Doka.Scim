using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationMemberRemovalTests
{
    private static readonly DateTimeOffset s_changedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Theory]
    [InlineData(true, true, true, true, true)]
    public void Full_RefOnlyMemberWithDisclosedReferenceAndObject_ReturnsAPatch(
        bool grantMember,
        bool grantPath,
        bool grantField,
        bool grantSource,
        bool hasTrustedBase
    )
    {
        // Arrange
        var (_, _, scope, state) = RefOnly(grantMember, grantSource, hasTrustedBase);
        var projection = RefProjection(grantField);

        // Act
        var full = state.Full(Change(scope), scope, projection, path => grantPath || path != "members.$ref");

        // Assert
        Assert.NotNull(full);
    }

    [Theory]
    [InlineData(false, true, true, true, true)]
    [InlineData(true, false, true, true, true)]
    [InlineData(true, true, false, true, true)]
    [InlineData(true, true, true, false, true)]
    [InlineData(true, true, true, true, false)]
    public void Full_RefOnlyMemberWithUndisclosedReferenceOrObject_ReturnsNull(
        bool grantMember,
        bool grantPath,
        bool grantField,
        bool grantSource,
        bool hasTrustedBase
    )
    {
        // Arrange
        var (_, _, scope, state) = RefOnly(grantMember, grantSource, hasTrustedBase);
        var projection = RefProjection(grantField);

        // Act
        var full = state.Full(Change(scope), scope, projection, path => grantPath || path != "members.$ref");

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void ParseElement_FullOfARefOnlyMemberRemoval_ReturnsOneRemoveOperation()
    {
        // Arrange
        var full = JsonSerializer.SerializeToElement(RefOnlyFull());

        // Act
        var normal = ScimPatchParser.ParseElement(full, ScimIdentityResourceTypes.Group);

        // Assert
        var operation = Assert.Single(normal);
        Assert.Equal(ScimPatchAction.Remove, operation.Action);
    }

    [Fact]
    public void Apply_FullOfARefOnlyMemberRemoval_ReproducesTheStoredResource()
    {
        // Arrange
        var (before, after, scope, _) = RefOnly(true, true, true);
        var normal = ScimPatchParser.ParseElement(
            JsonSerializer.SerializeToElement(RefOnlyFull()),
            ScimIdentityResourceTypes.Group);

        // Act
        var replayed = ScimPatchApplicator.Apply(
                before,
                ScimIdentityResourceTypes.Group,
                normal,
                new ScimFilterEvaluator(serviceBase: scope.ServiceBase))
            .Resource;

        // Assert
        Assert.True(JsonElement.DeepEquals(after, replayed));
    }

    [Theory]
    [InlineData("different")]
    public void Full_RemovalProvenBeforeLaterOperations_ReturnsAPatchWithoutTheAbsentMember(
        string neighbor
    )
    {
        // Arrange
        var scope = PlainScope();
        var (_, _, state) = Masked(neighbor);

        // Act
        var full = state.Full(Change(scope), scope, OpenProjection(), _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.DoesNotContain("absent", full.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Full_RemovalBesideAStoredMemberDifferingOnlyInCase_KeepsThatMemberOutOfTheRemoval()
    {
        // Arrange
        var scope = PlainScope();
        var (_, after, state) = Masked("A");

        // Act
        var full = state.Full(Change(scope), scope, OpenProjection(), _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.Equal(
            ["final"],
            after
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString())
                .ToArray());
    }

    [Theory]
    [InlineData("different")]
    public void ParseElement_FullOfAMaskedRemoval_ReturnsEveryOperationInOrder(
        string neighbor
    )
    {
        // Arrange
        var full = JsonSerializer.SerializeToElement(MaskedFull(neighbor));

        // Act
        var replay = ScimPatchParser.ParseElement(full, ScimIdentityResourceTypes.Group);

        // Assert
        Assert.Equal(
            [ScimPatchAction.Add, ScimPatchAction.Remove, ScimPatchAction.Replace],
            replay.Select(op => op.Action));
    }

    [Theory]
    [InlineData("different")]
    public void Apply_FullOfAMaskedRemoval_ReproducesTheStoredResource(
        string neighbor
    )
    {
        // Arrange
        var (before, after, _) = Masked(neighbor);
        var replay = ScimPatchParser.ParseElement(
            JsonSerializer.SerializeToElement(MaskedFull(neighbor)),
            ScimIdentityResourceTypes.Group);

        // Act
        var replayed = ScimPatchApplicator.Apply(
                before,
                ScimIdentityResourceTypes.Group,
                replay,
                new ScimFilterEvaluator())
            .Resource;

        // Assert
        Assert.True(JsonElement.DeepEquals(after, replayed));
    }

    private static ScimProvisioningScope PlainScope() => new("tenant", "source", "actor");

    private static ScimResourceProjection OpenProjection() => new(
        ScimIdentityResourceTypes.Group,
        _ => true,
        (_, _) => true);

    private static ScimResourceProjection RefProjection(
        bool grantField
    ) => new(ScimIdentityResourceTypes.Group, _ => true, (_, path) => grantField || path != "members.$ref");

    private static ScimPublicationChange Change(
        ScimProvisioningScope scope
    ) => new(
        scope,
        ScimIdentityResourceTypes.Group,
        "g",
        "PATCH",
        "txn",
        2,
        s_changedAt,
        ["members"]);

    private static ScimPublicationState State(
        JsonElement before,
        JsonElement after,
        ImmutableArray<ScimPatchOperation> request
    ) => new(new ScimResourceSnapshot(before, 1), new ScimResourceSnapshot(after, 2), request, []);

    private static JsonObject Representable(
        JsonObject? full
    ) => full ?? throw new InvalidOperationException("The fixture change has no Full payload.");

    private static (JsonElement Before, JsonElement After, ScimProvisioningScope Scope, ScimPublicationState State)
        RefOnly(
            bool grantMember,
            bool grantSource,
            bool hasTrustedBase
        )
    {
        var type = ScimIdentityResourceTypes.Group;
        var before = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "g",
                displayName = "team",
                members = new[]
                {
                    JsonSerializer.Deserialize<JsonElement>("""{"$ref":"Users/a"}"""),
                    JsonSerializer.Deserialize<JsonElement>("""{"value":"neighbor"}"""),
                },
            });

        var request = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                {"op":"Remove","path":"members","value":[{"value":"a"}]}]}
                """u8.ToArray(),
            type,
            ScimCompatibilityProfile.Entra);

        var scope = new ScimProvisioningScope(
            "tenant",
            "source",
            "actor",
            serviceBase: hasTrustedBase
                ? new Uri("https://example.test/scim/")
                : null,
            relatedIds: grantMember
                ? ["a", "neighbor"]
                : ["neighbor"],
            canRead: (_, path) => grantSource || path != "members.$ref");

        var after = ScimPatchApplicator.Apply(
                before,
                type,
                request,
                new ScimFilterEvaluator(),
                resolveGroupMemberId: member => ScimMembershipTarget.GetId(scope, member))
            .Resource;

        return (before, after, scope, State(before, after, request));
    }

    private static JsonObject RefOnlyFull()
    {
        var (_, _, scope, state) = RefOnly(true, true, true);

        return Representable(state.Full(Change(scope), scope, RefProjection(true), _ => true));
    }

    private static (JsonElement Before, JsonElement After, ScimPublicationState State) Masked(
        string neighbor
    )
    {
        var type = ScimIdentityResourceTypes.Group;
        var before = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "g",
                displayName = "team",
                members = new[] { new { value = neighbor } },
            });

        var request = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                {"op":"add","path":"members","value":[{"value":"a"}]},
                {"op":"Remove","path":"members","value":[{"value":"a"},{"value":"absent"}]},
                {"op":"replace","path":"members","value":[{"value":"final"}]}]}
                """u8.ToArray(),
            type,
            ScimCompatibilityProfile.Entra);

        var after = ScimPatchApplicator.Apply(before, type, request, new ScimFilterEvaluator())
            .Resource;

        return (before, after, State(before, after, request));
    }

    private static JsonObject MaskedFull(
        string neighbor
    )
    {
        var scope = PlainScope();

        return Representable(
            Masked(neighbor)
                .State
                .Full(Change(scope), scope, OpenProjection(), _ => true));
    }
}
