using System.Security.Cryptography;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimDeleteEventTests
{
    private const string Prefix = "urn:ietf:params:scim:event:";

    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public void Sign_DeleteEventWithAPayload_ThrowsArgumentException()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.Transition(ScimEventUris.Delete);
        Assert
            .IsType<JsonNode>(events["urn:ietf:params:scim:event:prov:delete"], exactMatch: false)["version"] = "1";

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/1",
            events,
            s_issuedAt,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("prov:delete", "feed:remove")]
    [InlineData("feed:remove", "prov:delete")]
    [InlineData("feed:add", "prov:delete:full")]
    [InlineData("feed:add", "prov:delete:notice")]
    public async Task VerifyAsync_ForbiddenDeleteDescription_ThrowsAfterSignatureVerification(
        string first,
        string second
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "receiver",
            ["jti"] = "deletion",
            ["iat"] = 1,
            ["sub_id"] = new JsonObject
            {
                ["format"] = "scim",
                ["uri"] = "/Users/1",
            },
            ["events"] = Events(first, second),
        };

        var wire = new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });

        var agreement = new ScimSetEventPolicy { CanIgnoreSupplement = (_, _) => true };

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            wire,
            "issuer",
            "receiver",
            key,
            eventPolicy: agreement));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [InlineData("prov:delete", "feed:remove")]
    [InlineData("feed:remove", "prov:delete")]
    [InlineData("feed:add", "prov:delete:full")]
    [InlineData("feed:add", "prov:delete:notice")]
    public void Sign_ForbiddenDeleteDescription_ThrowsArgumentException(
        string first,
        string second
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = Events(first, second);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/1",
            events,
            s_issuedAt,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    private static JsonObject Events(
        string first,
        string second
    ) => new()
    {
        [Prefix + first] = new JsonObject(),
        [Prefix + second] = new JsonObject(),
    };
}
