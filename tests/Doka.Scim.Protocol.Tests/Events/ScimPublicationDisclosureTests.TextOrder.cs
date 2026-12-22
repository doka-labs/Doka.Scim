using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    [Theory]
    [InlineData(ScimTextOrder.CodePoint, "B")]
    [InlineData(ScimTextOrder.UnicodeCollation, "a")]
    public void Full_RangeSelectorOnACaseExactValue_ReplaysThePatchInTheOrderOfTheStore(
        ScimTextOrder order,
        string kept
    )
    {
        // Arrange
        var (state, change, scope, type) = RangeSelectorChange(order, kept);

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
    }

    [Theory]
    [InlineData(ScimTextOrder.CodePoint, "a")]
    [InlineData(ScimTextOrder.UnicodeCollation, "B")]
    public void Full_RangeSelectorAppliedInAnotherOrder_ReturnsNull(
        ScimTextOrder order,
        string kept
    )
    {
        // Arrange
        var (state, change, scope, type) = RangeSelectorChange(order, kept);

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(full);
    }

    /// <summary>Removes the labels at or above one of the two values; the other one is kept.</summary>
    private static (ScimPublicationState State, ScimPublicationChange Change, ScimProvisioningScope Scope,
        ScimResourceTypeDefinition Type) RangeSelectorChange(
            ScimTextOrder order,
            string kept
        )
    {
        var type = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true, caseExact: true)]));

        var bound = order == ScimTextOrder.CodePoint
            ? "a"
            : "B";

        var patch = ScimPatchParser.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimMessageUris.PatchOp },
                    Operations = new[]
                    {
                        new
                        {
                            op = "remove",
                            path = $"labels[value ge \"{bound}\"]",
                        },
                    },
                }),
            type);

        var state = new ScimPublicationState(Labels(1, "B", "a"), Labels(2, kept), patch, [], order);
        var producer = new ScimProvisioningScope("tenant", "source", "writer");

        return (state, Change(producer, type, "asset", "PATCH", "operation", 2, "labels"),
            new ScimProvisioningScope("tenant", "source", "reader"), type);

        ScimResourceSnapshot Labels(
            long revision,
            params string[] labels
        ) => new(
            JsonSerializer.SerializeToElement(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    id = "asset",
                    labels,
                }),
            revision);
    }
}
