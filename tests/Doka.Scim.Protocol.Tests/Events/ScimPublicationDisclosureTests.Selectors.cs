using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    private const string ExtraSchema = "urn:example:asset:extra";
    private const string SettingsLabels = ExtraSchema + ":settings.labels";

    [Fact]
    public void Full_PrimitiveSelector_ReturnsTheAcceptedRequest()
    {
        // Arrange
        var (state, change, scope, type) = PrimitiveSelectorChange();

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.True(JsonElement.DeepEquals(PrimitiveSelectorRequest(), JsonSerializer.SerializeToElement(full)));
    }

    [Fact]
    public void ParseElement_FullOfAPrimitiveSelectorChange_ReturnsThreeOperations()
    {
        // Arrange
        var (state, change, scope, type) = PrimitiveSelectorChange();
        var wire = JsonSerializer.SerializeToElement(
            Representable(state.Full(change, scope, OpenProjection(type), _ => true)));

        // Act
        var operations = ScimPatchParser.ParseElement(wire, type);

        // Assert
        Assert.Equal(3, operations.Length);
    }

    [Fact]
    public void Full_ClearedExtensionChildBesideAWithheldSibling_ReturnsTheSelectorRemoveWithoutAValue()
    {
        // Arrange
        var (state, change, scope, type) = ClearedExtensionChild();

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
        var operation = Assert
            .IsType<JsonNode>(
                Assert.Single(
                    Assert
                        .IsType<JsonNode>(full["Operations"], exactMatch: false)
                        .AsArray()),
                exactMatch: false)
            .AsObject();

        Assert.Equal(
            "remove",
            operation["op"]
                ?.GetValue<string>());

        Assert.Equal(
            SettingsLabels + "[value eq \"blue\"]",
            operation["path"]
                ?.GetValue<string>());

        Assert.False(operation.ContainsKey("value"));
    }

    [Fact]
    public void Full_ClearedExtensionChildWithoutPathRelease_ReturnsNull()
    {
        // Arrange
        var (state, change, scope, type) = ClearedExtensionChild();

        // Act
        var full = state.Full(change, scope, OpenProjection(type), field => field != SettingsLabels);

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void Full_AuthorizedSelectorAboveTheDefaultConditionCount_ReturnsTheAcceptedRequest()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var (body, state, change, scope) = WideSelector();

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.True(JsonElement.DeepEquals(body, JsonSerializer.SerializeToElement(full)));
    }

    [Fact]
    public void Full_SelectorAttributeWithoutPathRelease_ReturnsNull()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var (_, state, change, scope) = WideSelector();

        // Act
        var full = state.Full(change, scope, OpenProjection(type), allowed => allowed != "emails.type");

        // Assert
        Assert.Null(full);
    }

    private static JsonElement PrimitiveSelectorRequest() => JsonSerializer.Deserialize<JsonElement>(
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
          {"op":"add","path":"labels","value":["new"]},
          {"op":"replace","path":"labels[value eq \"blue\"]","value":"red"},
          {"op":"remove","path":"labels[value eq \"new\"]"}]}
        """);

    private static (ScimPublicationState State, ScimPublicationChange Change, ScimProvisioningScope Scope,
        ScimResourceTypeDefinition Type) PrimitiveSelectorChange()
    {
        var type = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true)]));

        var accepted = ScimPatchParser.ParseElement(PrimitiveSelectorRequest(), type);

        JsonElement Snapshot(
            string[] labels
        ) => JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
                labels,
            });

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(Snapshot(["blue", "blue"]), 1),
            new ScimResourceSnapshot(Snapshot(["red", "red"]), 2),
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
            "labels"), scope, type);
    }

    private static (ScimPublicationState State, ScimPublicationChange Change, ScimProvisioningScope Scope,
        ScimResourceTypeDefinition Type) ClearedExtensionChild()
    {
        var type = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition("urn:example:asset", "Asset", []),
            [
                new ScimSchemaExtension(
                    new ScimSchemaDefinition(
                        ExtraSchema,
                        "Extra",
                        [
                            new ScimAttributeDefinition(
                                "settings",
                                ScimAttributeType.Complex,
                                subAttributes:
                                [
                                    new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true),
                                    new ScimAttributeDefinition("note", ScimAttributeType.Text),
                                ]),
                        ]),
                    false),
            ]);

        var body = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "remove",
                        path = SettingsLabels + "[value eq \"blue\"]",
                    },
                },
            });

        var accepted = ScimPatchParser.ParseElement(body, type);

        JsonElement Snapshot(
            object settings
        ) => JsonSerializer.SerializeToElement(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { type.BaseSchema.Id, ExtraSchema },
                ["id"] = "1",
                [ExtraSchema] = new { settings },
            });

        string[] labels = ["blue"];
        var state = new ScimPublicationState(
            new ScimResourceSnapshot(
                Snapshot(
                    new
                    {
                        labels,
                        note = "private",
                    }),
                1),
            new ScimResourceSnapshot(Snapshot(new { note = "private" }), 2),
            accepted,
            []);

        var scope = new ScimProvisioningScope(
            "tenant",
            "source",
            "actor",
            canRead: (_, field) => field != "settings.note");

        return (state, Change(
            scope,
            type,
            "1",
            "PATCH",
            "transaction",
            2,
            SettingsLabels), scope, type);
    }

    private static (JsonElement Body, ScimPublicationState State, ScimPublicationChange Change, ScimProvisioningScope
        Scope) WideSelector()
    {
        var type = ScimIdentityResourceTypes.User;
        var path = "emails[" + string.Join(" or ", Enumerable.Repeat("type eq \"work\"", 101)) + "].value";
        var body = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path,
                        value = "after",
                    },
                },
            });

        var request = ScimPatchParser.ParseElement(body, type, limits: new ScimFilterLimits(maximumConditions: 101));

        JsonElement Snapshot(
            string value
        ) => JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
                userName = "fixture",
                emails = new[]
                {
                    new
                    {
                        type = "work",
                        value,
                    },
                },
            });

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(Snapshot("before"), 1),
            new ScimResourceSnapshot(Snapshot("after"), 2),
            request,
            []);

        var scope = new ScimProvisioningScope("tenant", "source", "actor");

        return (body, state, Change(
            scope,
            type,
            "1",
            "PATCH",
            "transaction",
            2,
            "emails.value"), scope);
    }
}
