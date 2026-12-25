using System.Text.Json;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Provisioning;
using Doka.Scim.Protocol.Tests.Channels;

namespace Doka.Scim.Protocol.Tests.Provisioning;

/// <summary>The document every response is projected from carries only the list elements a channel may read.</summary>
public sealed class ScimGrantedSnapshotTypeValueTests
{
    private const string Tenant = "tenant";

    private static readonly ScimProvisioningScope s_scope = new(Tenant, "source", "actor");

    private static readonly ScimResourceSnapshot s_snapshot = new(
        JsonDocument
            .Parse(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"id":"1","userName":"ada","emails":[
                {"type":"other","value":"a@other.example"},{"type":"work","value":"a@work.example"},
                {"value":"a@untyped.example"}]}
                """)
            .RootElement
            .Clone(),
        1);

    [Fact]
    public void ReadDocument_ChannelGrantedOneTypeValue_KeepsOnlyTheElementsOfThatType()
    {
        // Arrange
        var scope = s_scope.WithChannel(
            "mail",
            ScimChannelTesting.Fields(
                Tenant,
                new ScimChannel(
                    "mail",
                    ScimChannelKind.Scim,
                    ScimChannelOperations.Read,
                    [],
                    [new ScimChannelResourceGrant("User", ["userName", "emails[type eq \"WORK\"]"])])
                {
                    TenantId = Tenant,
                }));

        // Act
        var document = ScimGrantedSnapshot.ReadDocument(s_snapshot, scope, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(["a@work.example"], Values(document.ToJsonString()));
    }

    [Fact]
    public void ReadDocument_ScopeWithoutChannel_KeepsEveryElement()
    {
        // Act
        var document = ScimGrantedSnapshot.ReadDocument(s_snapshot, s_scope, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(["a@other.example", "a@untyped.example", "a@work.example"], Values(document.ToJsonString()));
    }

    private static string[] Values(
        string document
    )
    {
        using var parsed = JsonDocument.Parse(document);

        return parsed
            .RootElement
            .GetProperty("emails")
            .EnumerateArray()
            .Select(email => email
                    .GetProperty("value")
                    .GetString()
                ?? string.Empty)
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
