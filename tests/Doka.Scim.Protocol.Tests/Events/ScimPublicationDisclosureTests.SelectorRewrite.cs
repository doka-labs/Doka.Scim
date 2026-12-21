using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    private const string MixedSelectorRequest = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
          {"op":"replace","path":"title","value":"renamed"},
          {"op":"replace","path":"labels[value eq \"blue\"]","value":"red"},
          {"op":"add","path":"labels","value":["new"]},
          {"op":"remove","path":"labels[value eq \"other\"]"}]}
        """;

    private static readonly string[] s_priorLabels = ["blue", "other", "blue"];
    private static readonly string[] s_committedLabels = ["red", "red", "new"];

    [Fact]
    public void Full_SelectorsBetweenPlainOperations_ReturnsTheAcceptedRequest()
    {
        // Arrange
        var (state, change, scope, type) = MixedSelectorChange(s_committedLabels);

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.True(
            JsonElement.DeepEquals(
                JsonSerializer.Deserialize<JsonElement>(MixedSelectorRequest),
                JsonSerializer.SerializeToElement(Representable(full))));
    }

    [Fact]
    public void Apply_FullOfASelectorChangeOnTheRecipientsPriorState_ReturnsTheCommittedValues()
    {
        // Arrange
        var (state, change, scope, type) = MixedSelectorChange(s_committedLabels);
        var wire = JsonSerializer.SerializeToElement(
            Representable(state.Full(change, scope, OpenProjection(type), _ => true)));

        var operations = ScimPatchParser.ParseElement(wire, type);

        // Act
        var replica = ScimPatchApplicator.Apply(
                MixedAsset(type, "prior", s_priorLabels),
                type,
                operations,
                new ScimFilterEvaluator())
            .Resource;

        // Assert
        Assert.Equal(
            s_committedLabels,
            replica
                .GetProperty("labels")
                .Deserialize<string[]>());

        Assert.Equal(
            "renamed",
            replica
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            "private",
            replica
                .GetProperty("note")
                .GetString());
    }

    [Theory]
    [InlineData("attribute")]
    [InlineData("path")]
    public void Full_SelectorChangeOfAListTheRecipientIsNotReleased_ReturnsNull(
        string missingRelease
    )
    {
        // Arrange
        var (state, change, scope, type) = MixedSelectorChange(s_committedLabels);
        var projection = new ScimResourceProjection(
            type,
            _ => true,
            (_, field) => missingRelease != "attribute" || field != "labels");

        // Act
        var full = state.Full(change, scope, projection, path => missingRelease != "path" || path != "labels");

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void Full_SelectorChangeWhoseOperationsDoNotReproduceTheCommittedState_ReturnsNull()
    {
        // Arrange
        var (state, change, scope, type) = MixedSelectorChange(["red", "red", "new", "unexplained"]);

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(full);
    }

    [Theory]
    [InlineData("remove", null)]
    [InlineData("replace", "\"red\"")]
    public void Full_SelectorChangeOfANeverReturnedListKeptOutsideTheSnapshot_ReturnsNull(
        string action,
        string? value
    )
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "labels",
                        ScimAttributeType.Text,
                        multiValued: true,
                        returned: ScimReturned.Never),
                    new ScimAttributeDefinition("title", ScimAttributeType.Text),
                ]));

        var selection = value is null
            ? $$"""{"op":"{{action}}","path":"labels[value eq \"blue\"]"}"""
            : $$"""{"op":"{{action}}","path":"labels[value eq \"blue\"]","value":{{value}}}""";

        var accepted = ScimPatchParser.ParseElement(
            JsonSerializer.Deserialize<JsonElement>(
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                  {"op":"replace","path":"title","value":"renamed"},{{selection}}]}
                """),
            type);

        // WHY: A store keeps never-returned values outside the resource snapshot, so neither state carries labels.
        JsonElement Snapshot(
            string title
        ) => JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
                title,
            });

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(Snapshot("prior"), 1),
            new ScimResourceSnapshot(Snapshot("renamed"), 2),
            accepted,
            ["labels"]);

        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "transaction",
            2,
            "title",
            "labels");

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(full);
    }

    private static JsonElement MixedAsset(
        ScimResourceTypeDefinition type,
        string title,
        string[] labels
    ) => JsonSerializer.SerializeToElement(
        new
        {
            schemas = new[] { type.BaseSchema.Id },
            id = "1",
            title,
            note = "private",
            labels,
        });

    private static (ScimPublicationState State, ScimPublicationChange Change, ScimProvisioningScope Scope,
        ScimResourceTypeDefinition Type) MixedSelectorChange(
            string[] committedLabels
        )
    {
        var type = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [
                    new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true),
                    new ScimAttributeDefinition("title", ScimAttributeType.Text),
                    new ScimAttributeDefinition("note", ScimAttributeType.Text),
                ]));

        var accepted = ScimPatchParser.ParseElement(
            JsonSerializer.Deserialize<JsonElement>(MixedSelectorRequest),
            type);

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(MixedAsset(type, "prior", s_priorLabels), 1),
            new ScimResourceSnapshot(MixedAsset(type, "renamed", committedLabels), 2),
            accepted,
            []);

        var scope = new ScimProvisioningScope("tenant", "source", "actor");

        return (state, Change(
            scope,
            type,
            "1",
            "PATCH",
            "transaction",
            2,
            "title",
            "labels"), scope, type);
    }
}
