using System.Text.Json;
using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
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
    [InlineData("")]
    [InlineData("\"id\":null,")]
    [InlineData("\"id\":1,")]
    [InlineData("\"id\":\"subject\",")]
    [InlineData("\"id\":\"Subject\",\"ID\":\"Subject\",")]
    public void Full_CreateWithoutOneCaseExactSubjectId_ReturnsNull(
        string property
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope("tenant", "source", "writer");
        var change = Change(scope, type, "Subject", "POST", "txn", 1);
        var state = CreatedSubject(property);

        // Act
        var result = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(result);
    }

    [Theory]
    [InlineData("\"Id\":\"Subject\",")]
    public void Full_CreateWithOneCaseExactSubjectId_ReturnsTheSubjectId(
        string property
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope("tenant", "source", "writer");
        var change = Change(scope, type, "Subject", "POST", "txn", 1);
        var state = CreatedSubject(property);

        // Act
        var result = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Subject", (string?)result["id"]);
    }

    [Theory]
    [InlineData("POST", "Other", "Other")]
    [InlineData("PUT", "Other", "Subject")]
    [InlineData("PATCH", "Other", "Other")]
    public void Full_SnapshotOfAnotherSubject_ReturnsNull(
        string method,
        string beforeId,
        string afterId
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var scope = new ScimProvisioningScope("tenant", "source", "writer");
        var state = DisplayNameChange(method, beforeId, afterId);
        var change = Change(
            scope,
            type,
            "Subject",
            method,
            "txn",
            2,
            "displayName");

        // Act
        var full = state.Full(change, scope, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(full);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public void Full_RecipientInTheSameTenantAndSource_ReturnsAPayload(
        string method
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var source = new ScimProvisioningScope("tenant", "source", "writer");
        var state = DisplayNameChange(method, "shared-id", "shared-id");
        var change = Change(
            source,
            type,
            "shared-id",
            method,
            "txn",
            2,
            "displayName");

        var recipient = new ScimProvisioningScope("tenant", "source", "subscriber");

        // Act
        var full = state.Full(change, recipient, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
    }

    [Theory]
    [InlineData("POST", "Tenant", "source")]
    [InlineData("POST", "tenant", "Source")]
    [InlineData("PUT", "Tenant", "source")]
    [InlineData("PUT", "tenant", "Source")]
    [InlineData("PATCH", "Tenant", "source")]
    [InlineData("PATCH", "tenant", "Source")]
    public void Full_RecipientInAnotherTenantOrSource_ReturnsNullWithoutConsultingFieldGrants(
        string method,
        string tenant,
        string inventory
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var source = new ScimProvisioningScope("tenant", "source", "writer");
        var state = DisplayNameChange(method, "shared-id", "shared-id");
        var change = Change(
            source,
            type,
            "shared-id",
            method,
            "txn",
            2,
            "displayName");

        var fieldChecks = 0;
        var recipient = new ScimProvisioningScope(
            tenant,
            inventory,
            "subscriber",
            canRead: (_, _) =>
            {
                fieldChecks++;
                return true;
            });

        // Act
        var full = state.Full(change, recipient, OpenProjection(type), _ => true);

        // Assert
        Assert.Null(full);
        Assert.Equal(0, fieldChecks);
    }

    private static ScimResourceProjection OpenProjection(
        ScimResourceTypeDefinition type
    ) => new(type, _ => true, (_, _) => true);

    private static ScimPublicationChange Change(
        ScimProvisioningScope producer,
        ScimResourceTypeDefinition type,
        string id,
        string method,
        string transaction,
        long revision,
        params string[] changedPaths
    ) => new(
        producer,
        type,
        id,
        method,
        transaction,
        revision,
        s_changedAt,
        changedPaths);

    private static JsonObject Representable(
        JsonObject? full
    ) => full ?? throw new InvalidOperationException("The fixture change has no Full payload.");

    private static ScimPublicationState CreatedSubject(
        string property
    )
    {
        var snapshot = JsonSerializer.Deserialize<JsonElement>(
            $$"""
            { {{property}} "schemas":["{{ScimIdentityResourceTypes.User.BaseSchema.Id}}"], "userName":"person" }
            """);

        return new ScimPublicationState(null, new ScimResourceSnapshot(snapshot, 1), [], []);
    }

    private static JsonElement NamedUser(
        string id,
        string name
    ) => JsonSerializer.SerializeToElement(
        new
        {
            schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
            id,
            userName = "person",
            displayName = name,
        });

    // WHY: A creation has no prior snapshot and only a PATCH carries the accepted operations.
    private static ScimPublicationState DisplayNameChange(
        string method,
        string beforeId,
        string afterId
    )
    {
        var patch = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
                "path":"displayName","value":"current"}]}
                """u8.ToArray(),
            ScimIdentityResourceTypes.User);

        return new ScimPublicationState(
            method == "POST"
                ? null
                : new ScimResourceSnapshot(NamedUser(beforeId, "prior"), 1),
            new ScimResourceSnapshot(NamedUser(afterId, "current"), 2),
            method == "PATCH"
                ? patch
                : [],
            []);
    }
}
