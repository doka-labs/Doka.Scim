using System.Text.Json;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Provisioning;

/// <summary>The PATCH that names a kept value has to parse, or a valid write would fail because of it.</summary>
public sealed class ScimRestoredFieldsTests
{
    [Fact]
    public void Operations_AttributeOfABluetoothPairingMethod_NamesItByTheSchemaOfTheMethod()
    {
        // Arrange
        const string method = "urn:ietf:params:scim:schemas:extension:pairingPassKey:2.0:Device";
        var type = ScimDeviceResourceTypes.Device;
        var extension = type
            .Extensions
            .Select(item => item.Schema)
            .Single(schema => ScimDeviceSchemas.TryGetBlePairingMethod(schema, method, out _));

        ScimDeviceSchemas.TryGetBlePairingMethod(extension, method, out var pairing);
        var attribute = pairing!.Attributes[0];
        var restored = new ScimRestoredFields();
        restored.Add(pairing.Id, attribute, JsonValue.Create(123456), JsonValue.Create(654321));
        var body = new JsonObject
        {
            [extension.Id] = new JsonObject { [method] = new JsonObject { [attribute.Name] = 123456 } },
        };

        // Act
        var operation = Assert.Single(Parse(type, restored.Operations(type, body)));

        // Assert
        var assignment = Assert.Single(operation.Assignments);
        Assert.Equal(
            (method, attribute.Name, 123456),
            (assignment.Path.SchemaId, assignment.Path.Parent.Name, assignment.Value.GetInt32()));
    }

    [Fact]
    public void Operations_ListWithServerDerivedParts_ParsesAsOneReplacement()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        type.BaseSchema.TryGetAttribute("members", out var members);
        JsonArray stored =
        [
            new JsonObject
            {
                ["value"] = "u-1",
                ["type"] = "User",
                ["$ref"] = "../Users/u-1",
                ["display"] = "Alice",
            },
        ];

        var restored = new ScimRestoredFields();
        restored.Add(type.BaseSchema.Id, members!, stored, new JsonArray(new JsonObject { ["value"] = "u-1" }));

        // Act
        var operation = Assert.Single(
            Parse(type, restored.Operations(type, new JsonObject { ["members"] = stored.DeepClone() })));

        // Assert
        Assert.Equal(ScimPatchAction.Replace, operation.Action);
        Assert.Equal(
            "members",
            Assert.Single(operation.Assignments)
                .Path.Parent.Name);
    }

    [Fact]
    public void Operations_ValueSpelledLikeTheStoredOne_NamesNothing()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        type.BaseSchema.TryGetAttribute("userName", out var userName);
        var restored = new ScimRestoredFields();
        restored.Add(type.BaseSchema.Id, userName!, JsonValue.Create("alice"), JsonValue.Create("alice"));

        // Act
        var operations = restored.Operations(type, new JsonObject { ["userName"] = "alice" });

        // Assert
        Assert.Empty(operations);
    }

    /// <summary>1.0 and 1.00 are the same number, but the store keeps the digits as they were sent.</summary>
    [Fact]
    public void Operations_NumberWithOtherDigits_NamesTheStoredDigits()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var attribute = new ScimAttributeDefinition("level", ScimAttributeType.FractionalNumber);
        var restored = new ScimRestoredFields();
        restored.Add(type.BaseSchema.Id, attribute, JsonNode.Parse("1.0"), JsonNode.Parse("1.00"));

        // Act
        var operations = restored.Operations(type, new JsonObject { ["level"] = JsonNode.Parse("1.0") });

        // Assert
        Assert.Equal("1.0", Assert.Single(operations)!["value"]!.ToJsonString());
    }

    private static ImmutableArray<ScimPatchOperation> Parse(
        ScimResourceTypeDefinition type,
        JsonArray operations
    ) => ScimPatchParser.ParseElement(
        JsonSerializer.SerializeToElement(
            new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                ["Operations"] = operations,
            }),
        type);
}
