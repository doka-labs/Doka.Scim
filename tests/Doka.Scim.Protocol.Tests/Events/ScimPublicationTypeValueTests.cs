using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;
using Doka.Scim.Protocol.Tests.Channels;

namespace Doka.Scim.Protocol.Tests.Events;

/// <summary>The Full payload of a channel's feed carries only the list elements of its granted type values.</summary>
public sealed class ScimPublicationTypeValueTests
{
    private const string Tenant = "tenant";

    private static readonly ScimResourceTypeDefinition s_type = ScimIdentityResourceTypes.User;

    private static readonly ScimProvisioningScope s_producer = new(Tenant, "source", "actor");

    private static readonly ScimResourceProjection s_open = new(s_type, _ => true, (_, _) => true);

    [Fact]
    public void Full_CreationForAChannelGrantedOneTypeValue_CarriesOnlyTheElementsOfThatType()
    {
        // Arrange
        var state = new ScimPublicationState(null, new ScimResourceSnapshot(User("a@work.example"), 1), [], []);

        // Act
        var full = state.Full(Change("POST"), Recipient(), s_open, _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.Equal(["a@work.example"], Values(full));
    }

    [Fact]
    public void Full_CreationForARecipientWithoutChannel_CarriesTheElementsOfEveryType()
    {
        // Arrange
        var state = new ScimPublicationState(null, new ScimResourceSnapshot(User("a@work.example"), 1), [], []);

        // Act
        var full = state.Full(Change("POST"), s_producer, s_open, _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.Equal(["a@other.example", "a@work.example"], Values(full));
    }

    [Fact]
    public void Full_PatchOfTheListForAChannelGrantedOneTypeValue_ReplacesTheListTheChannelSees()
    {
        // Arrange
        var state = Patched(
            """{"op":"replace","path":"emails","value":[{"type":"work","value":"b@work.example"}]}""",
            "b@work.example");

        // Act
        var full = state.Full(Change("PATCH", "emails"), Recipient(), s_open, _ => true);

        // Assert
        Assert.NotNull(full);
        var operation = Assert.Single(
            full["Operations"]
                ?.AsArray()
            ?? []);

        Assert.Equal(
            """{"op":"replace","path":"emails","value":[{"type":"work","value":"b@work.example"}]}""",
            operation?.ToJsonString());
    }

    [Fact]
    public void Full_PatchOfAnElementTheChannelCannotRead_ReturnsNoOperations()
    {
        // Arrange
        var state = new ScimPublicationState(
            new ScimResourceSnapshot(User("a@work.example"), 1),
            new ScimResourceSnapshot(User("a@work.example", "b@other.example"), 2),
            ScimPatchParser.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                    {"op":"replace","path":"emails[type eq \"other\"].value","value":"b@other.example"}]}
                    """u8.ToArray(),
                s_type),
            []);

        // Act
        var full = state.Full(Change("PATCH", "emails"), Recipient(), s_open, _ => true);

        // Assert
        Assert.Null(full);
    }

    [Fact]
    public void Full_PatchOfTheListForARecipientWithoutChannel_ReturnsTheOperations()
    {
        // Arrange
        var state = Patched(
            """{"op":"add","path":"emails","value":[{"type":"work","value":"b@work.example"}]}""",
            "a@work.example\"},{\"type\":\"work\",\"value\":\"b@work.example");

        // Act
        var full = state.Full(Change("PATCH", "emails"), s_producer, s_open, _ => true);

        // Assert
        Assert.NotNull(full);
    }

    private static ScimProvisioningScope Recipient() => s_producer.WithChannel(
        "mail",
        ScimChannelTesting.Fields(
            Tenant,
            new ScimChannel(
                "mail",
                ScimChannelKind.Scim,
                ScimChannelOperations.Read,
                [],
                [new ScimChannelResourceGrant("User", ["userName", "emails[type eq \"work\"]"])])
            {
                TenantId = Tenant,
            }));

    private static ScimPublicationChange Change(
        string method,
        params string[] changedPaths
    ) => new(
        s_producer,
        s_type,
        "1",
        method,
        "operation",
        2,
        new DateTimeOffset(
            2026,
            12,
            21,
            0,
            0,
            0,
            TimeSpan.Zero),
        changedPaths);

    private static ScimPublicationState Patched(
        string operation,
        string work
    ) => new(
        new ScimResourceSnapshot(User("a@work.example"), 1),
        new ScimResourceSnapshot(User(work), 2),
        ScimPatchParser.Parse(
            Encoding.UTF8.GetBytes(
                """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""" + operation + "]}"),
            s_type),
        []);

    private static JsonElement User(
        string work,
        string other = "a@other.example"
    ) => JsonDocument
        .Parse(
            $$"""
            {"schemas":["{{s_type.BaseSchema.Id}}"],"id":"1","userName":"ada","emails":[
            {"type":"other","value":"{{other}}"},{"type":"work","value":"{{work}}"}]}
            """)
        .RootElement
        .Clone();

    private static string[] Values(
        JsonObject full
    ) => (full["emails"] as JsonArray ?? [])
        .Select(email => email?["value"]
                ?.GetValue<string>()
            ?? string.Empty)
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
