using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    private const int RenameCount = 101;

    [Fact]
    public void Full_GroupOperationsAboveTheDefaultAdmissionLimit_ReturnsEveryAcceptedOperation()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "displayName");

        var body = Renames();
        var state = Renamed(body, "Group 100");

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.True(JsonElement.DeepEquals(body, JsonSerializer.SerializeToElement(full)));
    }

    [Fact]
    public void Full_GroupOperationsWithoutPathRelease_ReturnsNull()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "displayName");

        var state = Renamed(Renames(), "Group 100");

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => false);

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void Full_StoredResultDivergingFromTheAcceptedOperations_ReturnsNull()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "displayName");

        var divergent = Renamed(Renames(), "other");

        // Act
        var full = divergent.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void Full_PasswordRemovalWithReleasedFieldName_CarriesOnlyTheFieldName()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "password");

        var state = PasswordRemoval();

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
            "password",
            operation["path"]
                ?.GetValue<string>());

        Assert.False(operation.ContainsKey("value"));
    }

    [Fact]
    public void Full_PasswordRemovalWithoutReleasedFieldName_ReturnsNull()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "password");

        var state = PasswordRemoval();

        // Act
        var full = state.Full(change, scope, OpenProjection(type), path => path != "password");

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void Full_PatchWithEverySuppliedChildReleased_ReturnsAPayload()
    {
        // Arrange
        var type = TokenAsset(false);
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "tokens");

        var state = AddedToken(type);

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
    }

    [Fact]
    public void Full_PatchWithASuppliedChildNotReleased_ReturnsNull()
    {
        // Arrange
        var type = TokenAsset(false);
        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "tokens");

        var state = AddedToken(type);

        // Act
        var full = state.Full(change, scope, OpenProjection(type), field => field != "tokens.label");

        // Assert
        Assert.Null(full);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Full_RemoveWithAPrivateOrUnreleasedSelectorValue_ReturnsNull(
        bool privateCollection,
        bool denySelector
    )
    {
        // Arrange
        var type = TokenAsset(privateCollection);
        var request = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"remove",
                "path":"tokens[label eq \"fake-private\"]"}]}
                """u8.ToArray(),
            type);

        var before = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
                tokens = new[]
                {
                    new
                    {
                        label = "fake-private",
                        value = "synthetic",
                    },
                },
            });

        var after = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
            });

        var state = new ScimPublicationState(
            new ScimResourceSnapshot(before, 1),
            new ScimResourceSnapshot(after, 2),
            request,
            []);

        var scope = new ScimProvisioningScope("tenant", "source", "actor");
        var change = Change(
            scope,
            type,
            "1",
            "PATCH",
            "operation",
            2,
            "tokens");

        // Act
        var full = state.Full(change, scope, OpenProjection(type), field => !denySelector || field != "tokens.label");

        // Assert
        Assert.Null(full);
    }

    private static JsonElement Renames()
    {
        var operations = new object[RenameCount];
        for (var index = 0; index < RenameCount; index++)
        {
            operations[index] = new
            {
                op = "replace",
                path = "displayName",
                value = FormattableString.Invariant($"Group {index}"),
            };
        }

        return JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = operations,
            });
    }

    private static JsonElement NamedGroup(
        string name
    ) => JsonSerializer.SerializeToElement(
        new
        {
            schemas = new[] { ScimIdentityResourceTypes.Group.BaseSchema.Id },
            id = "1",
            displayName = name,
        });

    private static ScimPublicationState Renamed(
        JsonElement body,
        string storedName
    ) => new(
        new ScimResourceSnapshot(NamedGroup("original"), 1),
        new ScimResourceSnapshot(NamedGroup(storedName), 2),
        ScimPatchParser.ParseElement(body, ScimIdentityResourceTypes.Group, maximumOperations: RenameCount),
        []);

    private static ScimPublicationState PasswordRemoval()
    {
        var type = ScimIdentityResourceTypes.User;
        var request = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"remove",
                "path":"password"}]}
                """u8.ToArray(),
            type);

        var visible = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
                userName = "synthetic",
            });

        return new ScimPublicationState(
            new ScimResourceSnapshot(visible, 1),
            new ScimResourceSnapshot(visible, 2),
            request,
            ["password"]);
    }

    private static ScimResourceTypeDefinition TokenAsset(
        bool privateCollection
    ) => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "tokens",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    requiresProtectedStorage: privateCollection,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                    ]),
            ]));

    private static ScimPublicationState AddedToken(
        ScimResourceTypeDefinition type
    )
    {
        var request = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"tokens",
                "value":[{"label":"synthetic","value":"visible"}]}]}
                """u8.ToArray(),
            type);

        var before = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
            });

        var after = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
                tokens = new[]
                {
                    new
                    {
                        label = "synthetic",
                        value = "visible",
                    },
                },
            });

        return new ScimPublicationState(
            new ScimResourceSnapshot(before, 1),
            new ScimResourceSnapshot(after, 2),
            request,
            []);
    }
}
