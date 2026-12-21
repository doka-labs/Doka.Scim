using System.Security.Cryptography;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimFullChangeTests
{
    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Theory]
    [InlineData("PUT", """{"SCHEMAS":["urn:custom:base","https://example.org/ext"],"label":null}""")]
    [InlineData(
        "PATCH",
        """[{"Op":"ADD","VaLuE":{"custom":"x"}},"""
        + """{"op":"replace","path":"urn:example:schema:entries[value eq \"a\"].title","value":false},"""
        + """{"op":"remove","path":"extra"}]""")]
    public void Provisioning_ValidProcessedChange_KeepsTheEnvelope(
        string method,
        string body
    )
    {
        // Arrange
        var data = Data(method, body, true);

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
    [InlineData("PUT", """{"SCHEMAS":["urn:custom:base","https://example.org/ext"],"label":null}""")]
    [InlineData(
        "PATCH",
        """[{"Op":"ADD","VaLuE":{"custom":"x"}},"""
        + """{"op":"replace","path":"urn:example:schema:entries[value eq \"a\"].title","value":false},"""
        + """{"op":"remove","path":"extra"}]""")]
    public async Task VerifyAsync_ValidProcessedChangeSignedByTheCodec_KeepsTheEnvelope(
        string method,
        string body
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var data = Data(method, body, true);
        var token = Sign(Events(method, data), signing);

        // Act
        var verified = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                data,
                JsonNode.Parse(
                    verified
                        .GetProperty("events")
                        .GetProperty(Uri(method))
                        .GetProperty("data")
                        .GetRawText())));
    }

    [Theory]
    [InlineData("PUT", """{"SCHEMAS":["urn:custom:base","https://example.org/ext"],"label":null}""")]
    [InlineData(
        "PATCH",
        """[{"Op":"ADD","VaLuE":{"custom":"x"}},"""
        + """{"op":"replace","path":"urn:example:schema:entries[value eq \"a\"].title","value":false},"""
        + """{"op":"remove","path":"extra"}]""")]
    public async Task VerifyAsync_ValidProcessedChangeSignedIndependently_KeepsTheEnvelope(
        string method,
        string body
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var data = Data(method, body, true);
        var token = SignIndependently(Events(method, data), signing);

        // Act
        var verified = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                data,
                JsonNode.Parse(
                    verified
                        .GetProperty("events")
                        .GetProperty(Uri(method))
                        .GetProperty("data")
                        .GetRawText())));
    }

    [Theory]
    [InlineData("PUT", """{"schemas":[null]}""")]
    [InlineData("PUT", """{"schemas":["private-fixture"]}""")]
    [InlineData("PUT", """{"schemas":["urn:a:b","urn:a:b"]}""")]
    [InlineData("PATCH", "[null]")]
    [InlineData("PATCH", """[{"op":"private-fixture","value":true}]""")]
    [InlineData("PATCH", """[{"op":"remove"}]""")]
    [InlineData("PATCH", """[{"op":"replace","path":"custom"}]""")]
    [InlineData("PATCH", """[{"op":"add","value":false}]""")]
    [InlineData("PATCH", """[{"op":"remove","path":"items["}]""")]
    [InlineData("PATCH", """[{"op":"remove","OP":"replace","path":"custom","value":"x"}]""")]
    public void Provisioning_InvalidProcessedChange_ThrowsWithoutEchoingTheValue(
        string method,
        string body
    )
    {
        // Arrange
        var data = Data(method, body, false);

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Provisioning(method, null, data));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error);
        Assert.DoesNotContain("private-fixture", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PUT", """{"schemas":[null]}""")]
    [InlineData("PUT", """{"schemas":["private-fixture"]}""")]
    [InlineData("PUT", """{"schemas":["urn:a:b","urn:a:b"]}""")]
    [InlineData("PATCH", "[null]")]
    [InlineData("PATCH", """[{"op":"private-fixture","value":true}]""")]
    [InlineData("PATCH", """[{"op":"remove"}]""")]
    [InlineData("PATCH", """[{"op":"replace","path":"custom"}]""")]
    [InlineData("PATCH", """[{"op":"add","value":false}]""")]
    [InlineData("PATCH", """[{"op":"remove","path":"items["}]""")]
    [InlineData("PATCH", """[{"op":"remove","OP":"replace","path":"custom","value":"x"}]""")]
    public void Sign_InvalidProcessedChange_ThrowsWithoutEchoingTheValue(
        string method,
        string body
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = Events(method, Data(method, body, false));

        // Act
        var error = Record.Exception(() => Sign(events, signing));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error);
        Assert.DoesNotContain("private-fixture", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PUT", """{"schemas":[null]}""")]
    [InlineData("PUT", """{"schemas":["private-fixture"]}""")]
    [InlineData("PUT", """{"schemas":["urn:a:b","urn:a:b"]}""")]
    [InlineData("PATCH", "[null]")]
    [InlineData("PATCH", """[{"op":"private-fixture","value":true}]""")]
    [InlineData("PATCH", """[{"op":"remove"}]""")]
    [InlineData("PATCH", """[{"op":"replace","path":"custom"}]""")]
    [InlineData("PATCH", """[{"op":"add","value":false}]""")]
    [InlineData("PATCH", """[{"op":"remove","path":"items["}]""")]
    [InlineData("PATCH", """[{"op":"remove","OP":"replace","path":"custom","value":"x"}]""")]
    public async Task VerifyAsync_InvalidProcessedChangeSignedIndependently_ThrowsWithoutEchoingTheValue(
        string method,
        string body
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(Events(method, Data(method, body, false)), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.DoesNotContain("private-fixture", failure.Message, StringComparison.Ordinal);
    }

    private static string Uri(
        string method
    ) => method == "PUT"
        ? "urn:ietf:params:scim:event:prov:put:full"
        : "urn:ietf:params:scim:event:prov:patch:full";

    // WHY: A valid PATCH envelope is written with mixed-case member names, which the three boundaries must accept.
    private static JsonObject Data(
        string method,
        string body,
        bool valid
    ) => method == "PUT"
        ? Assert
            .IsType<JsonNode>(JsonNode.Parse(body), exactMatch: false)
            .AsObject()
        : new JsonObject
        {
            [valid
                ? "sChEmAs"
                : "schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
            [valid
                ? "oPeRaTiOnS"
                : "Operations"] = JsonNode.Parse(body),
        };

    private static JsonObject Events(
        string method,
        JsonObject data
    ) => new() { [Uri(method)] = new JsonObject { ["data"] = data } };

    private static string Sign(
        JsonObject events,
        SigningCredentials signing
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        null,
        "/Custom/1",
        events,
        s_issuedAt,
        signing);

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
                ["uri"] = "/Custom/1",
            },
            ["events"] = events,
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }
}
