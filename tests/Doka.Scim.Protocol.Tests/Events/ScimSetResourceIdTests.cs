using System.Security.Cryptography;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimSetResourceIdTests
{
    private const string External = "client-bulkId-marker";
    private const string Alias = "/Custom/independent";

    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Theory]
    [InlineData("PUT", null)]
    [InlineData("PUT", "record-A")]
    [InlineData("POST", "before-BulkId-after")]
    [InlineData("PUT", "bulkID")]
    [InlineData("POST", ".")]
    public void Provisioning_ValidResourceIdentifier_KeepsTheResource(
        string method,
        string? resourceId
    )
    {
        // Arrange
        var data = Data(resourceId);

        // Act
        var events = ScimSecurityEvents.Provisioning(method, null, data);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                data,
                Assert
                    .IsType<JsonNode>(events[Uri(method)], exactMatch: false)["data"]));
    }

    [Theory]
    [InlineData("PUT", null, null)]
    [InlineData("PUT", "record-A", null)]
    [InlineData("PUT", null, "record-A")]
    [InlineData("POST", "before-BulkId-after", "before-BulkId-after")]
    [InlineData("PUT", "bulkID", "bulkID")]
    [InlineData("POST", ".", ".")]
    public async Task VerifyAsync_ConsistentIdentifiersSignedByTheCodec_ReturnsTheSubject(
        string method,
        string? resourceId,
        string? subjectId
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var policy = Policy(Identifiers(subjectId));
        var token = Sign(Events(method, resourceId), signing, policy);

        // Act
        var result = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key, eventPolicy: policy);

        // Assert
        Assert.Equal(
            External,
            result
                .GetProperty("sub_id")
                .GetProperty("externalId")
                .GetString());
    }

    [Theory]
    [InlineData("PUT", null, null)]
    [InlineData("PUT", "record-A", null)]
    [InlineData("PUT", null, "record-A")]
    [InlineData("POST", "before-BulkId-after", "before-BulkId-after")]
    [InlineData("PUT", "bulkID", "bulkID")]
    [InlineData("POST", ".", ".")]
    public async Task VerifyAsync_ConsistentIdentifiersSignedIndependently_ReturnsTheSubject(
        string method,
        string? resourceId,
        string? subjectId
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var identifiers = Identifiers(subjectId);
        var policy = Policy(identifiers);
        var token = SignIndependently(Events(method, resourceId), identifiers, signing);

        // Act
        var result = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key, eventPolicy: policy);

        // Assert
        Assert.Equal(
            External,
            result
                .GetProperty("sub_id")
                .GetProperty("externalId")
                .GetString());
    }

    [Theory]
    [InlineData("POST", "bulkId")]
    [InlineData("PUT", "before-bulkId-after")]
    public void Provisioning_ResourceIdentifierWithABulkIdMarker_ThrowsArgumentException(
        string method,
        string resourceId
    )
    {
        // Arrange
        var data = Data(resourceId);

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Provisioning(method, null, data));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("POST", "bulkId", null)]
    [InlineData("PUT", "before-bulkId-after", null)]
    [InlineData("PUT", null, "before-bulkId-after")]
    [InlineData("PUT", "record-A", "record-a")]
    public void Sign_InvalidOrInconsistentIdentifiers_ThrowsWithoutEchoingTheIdentifier(
        string method,
        string? resourceId,
        string? subjectId
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var policy = Policy(Identifiers(subjectId));
        var events = Events(method, resourceId);

        // Act
        var error = Record.Exception(() => Sign(events, signing, policy));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error);
        Assert.DoesNotContain(
            resourceId ?? Assert.IsType<string>(subjectId, exactMatch: false),
            failure.Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("POST", "bulkId", null)]
    [InlineData("PUT", "before-bulkId-after", null)]
    [InlineData("PUT", null, "before-bulkId-after")]
    [InlineData("PUT", "record-A", "record-a")]
    public async Task VerifyAsync_InvalidOrInconsistentIdentifiers_ThrowsWithoutEchoingTheIdentifier(
        string method,
        string? resourceId,
        string? subjectId
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var identifiers = Identifiers(subjectId);
        var policy = Policy(identifiers);
        var independent = SignIndependently(Events(method, resourceId), identifiers, signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            independent,
            "issuer",
            "receiver",
            key,
            eventPolicy: policy));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.DoesNotContain(
            resourceId ?? Assert.IsType<string>(subjectId, exactMatch: false),
            failure.Message,
            StringComparison.Ordinal);
    }

    private static string Uri(
        string method
    ) => method == "POST"
        ? "urn:ietf:params:scim:event:prov:create:full"
        : "urn:ietf:params:scim:event:prov:put:full";

    private static JsonObject Data(
        string? resourceId
    )
    {
        var data = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:custom:resource"),
            ["externalId"] = External,
        };

        if (resourceId is not null)
        {
            data["ID"] = resourceId;
        }

        return data;
    }

    private static JsonObject Events(
        string method,
        string? resourceId
    ) => new() { [Uri(method)] = new JsonObject { ["data"] = Data(resourceId) } };

    private static JsonObject Identifiers(
        string? subjectId
    )
    {
        var identifiers = new JsonObject
        {
            ["externalId"] = External,
            ["custom"] = External,
        };

        if (subjectId is not null)
        {
            identifiers["id"] = subjectId;
        }

        return identifiers;
    }

    private static ScimSetEventPolicy Policy(
        JsonObject identifiers
    ) => new()
    {
        SelectOutboundIdentifiers = _ => identifiers,
        AllowsSubjectIdentifier = (name, value) => name == "custom" && value.ValueEquals(External),
    };

    private static string Sign(
        JsonObject events,
        SigningCredentials signing,
        ScimSetEventPolicy policy
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        null,
        Alias,
        events,
        s_issuedAt,
        null,
        signing,
        policy);

    private static string SignIndependently(
        JsonObject events,
        JsonObject identifiers,
        SigningCredentials signing
    )
    {
        var sub = identifiers
            .DeepClone()
            .AsObject();

        sub["format"] = "scim";
        sub["uri"] = Alias;
        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "receiver",
            ["jti"] = "fixture",
            ["iat"] = 1,
            ["sub_id"] = sub,
            ["events"] = events,
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }
}
