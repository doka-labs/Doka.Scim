using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    private const string Labels = "urn:example:labels";

    [Theory]
    [InlineData("PATCH", false)]
    [InlineData("PUT", false)]
    [InlineData("PATCH", true)]
    [InlineData("PUT", true)]
    public void Full_ManagerReferenceOutsideTheRecipientsCatalog_ReturnsNull(
        string method,
        bool sourceSpecific
    )
    {
        // Arrange
        var (state, change, recipient, type) = ManagerReplacement(method, sourceSpecific, "Staff/other");

        // Act
        var full = state.Full(change, recipient, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(full);
    }

    [Theory]
    [InlineData("PATCH", false)]
    [InlineData("PUT", false)]
    [InlineData("PATCH", true)]
    [InlineData("PUT", true)]
    public void Full_ManagerReferenceInTheRecipientsCatalog_ReturnsAPayload(
        string method,
        bool sourceSpecific
    )
    {
        // Arrange
        var (state, change, recipient, type) = ManagerReplacement(method, sourceSpecific, "Staff/B%2FC");

        // Act
        var full = state.Full(change, recipient, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
    }

    [Fact]
    public void Full_PrimitiveSelectorBetweenTwoManagerAssignments_KeepsTheSelector()
    {
        // Arrange
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var type = LabeledUser();
        var body = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = enterprise + ":manager.$ref",
                        value = "Users/B",
                    },
                    new
                    {
                        op = "replace",
                        path = Labels + ":labels[value eq \"old\"]",
                        value = "new",
                    },
                    new
                    {
                        op = "replace",
                        path = enterprise + ":manager.value",
                        value = "B",
                    },
                },
            });

        var accepted = ScimPatchParser.ParseElement(body, type);
        var scope = new ScimProvisioningScope("tenant", "source", "actor").WithServiceBase(
            new Uri("https://example.test/scim/"));

        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "transaction",
            2,
            enterprise + ":manager.$ref",
            Labels + ":labels",
            enterprise + ":manager.value");

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(LabeledUserSnapshot(type, "A", "old"), 1),
            new ScimResourceSnapshot(LabeledUserSnapshot(type, "B", "new"), 2),
            accepted,
            []);

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
        var operations = Assert
            .IsType<JsonNode>(full["Operations"], exactMatch: false)
            .AsArray();

        Assert.Equal(3, operations.Count);
        Assert.Equal(Labels + ":labels[value eq \"old\"]", (string?)operations[1]?["path"]);
        Assert.Equal("new", (string?)operations[1]?["value"]);
    }

    [Fact]
    public void Full_WriteDroppedAReferenceThePatchDoesNotName_ReturnsNull()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var path = ScimIdentitySchemas.EnterpriseUser.Id + ":manager.value";
        var scope = new ScimProvisioningScope("tenant", "source", "actor").WithServiceBase(
            new Uri("https://example.test/scim/"));

        var accepted = ScimPatchParser.ParseElement(
            JsonSerializer.SerializeToElement(
                new
                {
                    schemas = new[] { ScimMessageUris.PatchOp },
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path,
                            value = "B",
                        },
                    },
                }),
            type);

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(ManagedUserSnapshot(type, Manager("A", "Users/A")), 1),
            new ScimResourceSnapshot(ManagedUserSnapshot(type, new JsonObject { ["value"] = "B" }), 2),
            accepted,
            []);

        // Act
        var full = state.Full(
            Change(
                scope,
                type,
                "1",
                "PATCH",
                "transaction",
                2,
                path),
            scope,
            OpenProjection(type),
            _ => true);

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void Full_EntraManagerIdentifier_ReturnsTheStandardForm()
    {
        // Act
        var full = PublishManagerIdentifier(
            "manager",
            JsonValue.Create("B"),
            ScimCompatibilityProfile.Entra,
            readsReference: true);

        // Assert
        var operation = Assert.Single(
            Assert.IsType<JsonArray>(
                Assert
                    .IsType<JsonObject>(full)["Operations"]));

        Assert.Equal(ScimIdentitySchemas.EnterpriseUser.Id + ":manager", (string?)operation?["path"]);
        Assert.Equal("B", (string?)operation?["value"]?["value"]);
    }

    [Fact]
    public void Full_ManagerReferenceClearedForARecipientWithoutTheReference_ReturnsNullInBothForms()
    {
        // Act
        var entra = PublishManagerIdentifier(
            "manager",
            JsonValue.Create("B"),
            ScimCompatibilityProfile.Entra,
            readsReference: false);

        var standard = PublishManagerIdentifier(
            ScimIdentitySchemas.EnterpriseUser.Id + ":manager",
            new JsonObject
            {
                ["value"] = "B",
                ["$ref"] = null,
            },
            ScimCompatibilityProfile.Default,
            readsReference: false);

        // Assert
        Assert.Null(entra);
        Assert.Null(standard);
    }

    private static JsonObject? PublishManagerIdentifier(
        string path,
        JsonNode value,
        ScimCompatibilityProfile profile,
        bool readsReference
    )
    {
        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope(
            "tenant",
            "source",
            "actor",
            serviceBase: new Uri("https://example.test/scim/"));

        var body = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "add",
                        path,
                        value,
                    },
                },
            });

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(ManagedUserSnapshot(type, Manager("A", "Users/A")), 1),
            new ScimResourceSnapshot(ManagedUserSnapshot(type, new JsonObject { ["value"] = "B" }), 2),
            ScimPatchParser.ParseElement(body, type, profile),
            []);

        return state.Full(
            Change(
                scope,
                type,
                "1",
                "PATCH",
                "transaction",
                2,
                ScimIdentitySchemas.EnterpriseUser.Id + ":manager.value"),
            scope,
            new ScimResourceProjection(type, static _ => true, (_, field) => readsReference || field != "manager.$ref"),
            _ => true);
    }

    private static (ScimPublicationState State, ScimPublicationChange Change, ScimProvisioningScope Recipient,
        ScimResourceTypeDefinition Type) ManagerReplacement(
            string method,
            bool sourceSpecific,
            string reference
        )
    {
        var type = new ScimResourceTypeDefinition(
            "User",
            "/Staff",
            ScimIdentitySchemas.User,
            ScimIdentityResourceTypes.User.Extensions);

        var path = ScimIdentitySchemas.EnterpriseUser.Id + ":manager";
        var producer = new ScimProvisioningScope(
            "tenant",
            "source",
            "writer",
            serviceBase: new Uri("https://example.test/scim/"));

        var recipient = new ScimProvisioningScope(
            "tenant",
            "source",
            "recipient",
            serviceBase: producer.ServiceBase,
            referenceTypes: sourceSpecific
                ? [type]
                : null).WithReferenceCatalog(
            sourceSpecific
                ? ScimResourceCatalog.Standard
                : new ScimResourceCatalog([type]));

        var manager = Manager("B/C", reference);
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
                        value = manager,
                    },
                },
            });

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(ManagedUserSnapshot(type, Manager("A", "Staff/A")), 1),
            new ScimResourceSnapshot(ManagedUserSnapshot(type, manager), 2),
            method == "PATCH"
                ? ScimPatchParser.ParseElement(body, type)
                : [],
            []);

        return (state, Change(
            producer,
            type,
            "1",
            method,
            "transaction",
            2,
            path), recipient, type);
    }

    private static JsonObject Manager(
        string id,
        string reference
    ) => new()
    {
        ["value"] = id,
        ["$ref"] = reference,
    };

    private static JsonElement ManagedUserSnapshot(
        ScimResourceTypeDefinition type,
        JsonObject manager
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

        return JsonSerializer.SerializeToElement(
            new JsonObject
            {
                ["schemas"] = new JsonArray(type.BaseSchema.Id, enterprise),
                ["id"] = "1",
                ["userName"] = "person",
                [enterprise] = new JsonObject { ["manager"] = manager },
            });
    }

    private static ScimResourceTypeDefinition LabeledUser() => new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            .. ScimIdentityResourceTypes.User.Extensions,
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Labels,
                    "Extra",
                    [new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true)]),
                false),
        ]);

    private static JsonElement LabeledUserSnapshot(
        ScimResourceTypeDefinition type,
        string managerId,
        string label
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

        return JsonSerializer.SerializeToElement(
            new JsonObject
            {
                ["schemas"] = new JsonArray(type.BaseSchema.Id, enterprise, Labels),
                ["id"] = "1",
                ["userName"] = "person",
                [enterprise] = new JsonObject
                {
                    ["manager"] = new JsonObject
                    {
                        ["value"] = managerId,
                        ["$ref"] = "Users/" + managerId,
                    },
                },
                [Labels] = new JsonObject { ["labels"] = new JsonArray(label) },
            });
    }
}
