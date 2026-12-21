using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimKnownEventPayloadTests
{
    private const string Custom = "urn:fixture:custom:event";

    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    private static readonly ScimSetEventPolicy s_denied = new()
    {
        CanIgnoreSupplement = (id, _) => id == Custom,
        PermitsEvent = _ => false,
    };

    private static readonly ScimSetEventPolicy s_allowed = new() { CanIgnoreSupplement = (id, _) => id == Custom };

    [Theory]
    [InlineData("feed:add", """{"attributes":[]}""")]
    [InlineData("feed:remove", """{"data":{}}""")]
    [InlineData("prov:activate", """{"attributes":[]}""")]
    [InlineData("prov:deactivate", """{"data":{}}""")]
    [InlineData("prov:delete", """{"version":"opaque"}""")]
    [InlineData("prov:put:notice", """{"attributes":["name"],"version":2}""")]
    [InlineData("feed:add", """{"version":null}""")]
    [InlineData("prov:create:full", """{"data":{"schemas":["urn:custom:record"],"id":"id"},"version":{}}""")]
    public void Sign_InvalidKnownPayload_ThrowsArgumentException(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = Events(name, json);

        // Act
        var error = Record.Exception(() => Sign(events, signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("feed:add", """{"attributes":[]}""")]
    [InlineData("feed:remove", """{"data":{}}""")]
    [InlineData("prov:activate", """{"attributes":[]}""")]
    [InlineData("prov:deactivate", """{"data":{}}""")]
    [InlineData("prov:delete", """{"version":"opaque"}""")]
    [InlineData("prov:put:notice", """{"attributes":["name"],"version":2}""")]
    [InlineData("feed:add", """{"version":null}""")]
    [InlineData("prov:create:full", """{"data":{"schemas":["urn:custom:record"],"id":"id"},"version":{}}""")]
    public async Task VerifyAsync_InvalidKnownPayloadSignedIndependently_ThrowsScimProtocolException(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(Events(name, json), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            independent,
            "issuer",
            "receiver",
            key,
            eventPolicy: s_allowed));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [InlineData("prov:patch:notice", """{"attributes":[],"version":"a330bc54f0671c9"}""")]
    [InlineData("feed:add", """{"version":"W/\"v2\""}""")]
    [InlineData("prov:put:full", """{"data":{"schemas":["urn:custom:record"]},"version":"\"v3\""}""")]
    public async Task VerifyAsync_ValidKnownPayloadSignedByTheCodec_ReturnsThePayload(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var events = Events(name, json);
        var token = Sign(events, signing);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key, eventPolicy: s_allowed);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                events[Uri(name)],
                JsonNode.Parse(
                    claims
                        .GetProperty("events")
                        .GetProperty(Uri(name))
                        .GetRawText())));
    }

    [Theory]
    [InlineData("prov:patch:notice", """{"attributes":[],"version":"a330bc54f0671c9"}""")]
    [InlineData("feed:add", """{"version":"W/\"v2\""}""")]
    [InlineData("prov:put:full", """{"data":{"schemas":["urn:custom:record"]},"version":"\"v3\""}""")]
    public async Task VerifyAsync_ValidKnownPayloadSignedIndependently_ReturnsThePayload(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var events = Events(name, json);
        var token = SignIndependently(events, signing);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key, eventPolicy: s_allowed);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                events[Uri(name)],
                JsonNode.Parse(
                    claims
                        .GetProperty("events")
                        .GetProperty(Uri(name))
                        .GetRawText())));
    }

    [Theory]
    [InlineData("prov:patch:notice", """{"attributes":[],"version":"a330bc54f0671c9"}""")]
    [InlineData("feed:add", """{"version":"W/\"v2\""}""")]
    [InlineData("prov:put:full", """{"data":{"schemas":["urn:custom:record"]},"version":"\"v3\""}""")]
    public async Task VerifyAsync_ReceiverDeniesAValidEventSignedByTheCodec_ThrowsScimProtocolException(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var token = Sign(Events(name, json), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: s_denied));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [InlineData("prov:patch:notice", """{"attributes":[],"version":"a330bc54f0671c9"}""")]
    [InlineData("feed:add", """{"version":"W/\"v2\""}""")]
    [InlineData("prov:put:full", """{"data":{"schemas":["urn:custom:record"]},"version":"\"v3\""}""")]
    public async Task VerifyAsync_ReceiverDeniesAValidEventSignedIndependently_ThrowsScimProtocolException(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var token = SignIndependently(Events(name, json), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: s_denied));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static string Uri(
        string name
    ) => "urn:ietf:params:scim:event:" + name;

    private static JsonObject Events(
        string name,
        string json
    ) => new()
    {
        [Uri(name)] = JsonNode.Parse(json),
        [Custom] = new JsonObject { ["version"] = 42 },
    };

    private static string Sign(
        JsonObject events,
        SigningCredentials signing
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        null,
        "/Users/id",
        events,
        s_issuedAt,
        null,
        signing,
        s_denied);

    private static string SignIndependently(
        JsonObject events,
        SigningCredentials signing
    )
    {
        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "receiver",
            ["jti"] = "fixture",
            ["iat"] = 1,
            ["sub_id"] = new JsonObject
            {
                ["format"] = "scim",
                ["uri"] = "/Users/id",
            },
            ["events"] = events,
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }
}
