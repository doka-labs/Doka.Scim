using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimCompletionShapeTests
{
    private const string Resource = """{"schemas":["urn:example:custom"],"id":"1"}""";
    private const string Error = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:Error"],"status":"400"}""";

    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    public static TheoryData<string> CompletionsInAnotherShape =>
    [
        $$"""{"method":"PUT","status":200,"response":{{Resource}}}""",
        $$"""{"method":"PUT","status":{"code":"200"},"response":{{Resource}}}""",
        $$"""{"method":"PUT","status":"20","response":{{Resource}}}""",
        $$"""{"method":"PUT","status":"2000","response":{{Resource}}}""",
        $$"""{"method":"PUT","status":"0200","response":{{Resource}}}""",
        $$"""{"method":"PUT","status":"+20","response":{{Resource}}}""",
        $$"""{"method":"PUT","status":"OK ","response":{{Resource}}}""",
        $$"""{"method":"PUT","status":"202","response":{{Resource}}}""",
        $$"""{"method":"PUT","status":"308","response":{{Resource}}}""",
        $$"""{"method":"DELETE","status":"204","response":{{Resource}}}""",
        """{"method":"PUT","status":"400"}""",
        $$"""{"method":"PUT","status":"404","response":{{Error}}}""",
        """{"method":"PUT","status":"400","response":{"schemas":"""
        + """["urn:ietf:params:scim:api:messages:2.0:Error"],"status":400}}""",
        $$"""{"method":"GET","status":"200","response":{{Resource}}}""",
        $$"""{"method":7,"status":"200","response":{{Resource}}}""",
        $$"""{"status":"200","response":{{Resource}}}""",
        """{"method":"PUT"}""",
        $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkResponse"],"Operations":["""
        + $$"""{"method":"PUT","status":"200","response":{{Resource}}}]}""",
        $$"""{"data":{"method":"PUT","status":"200","response":{{Resource}} } }""",
        $$"""{"attributes":{"method":"PUT","status":"200","response":{{Resource}} } }""",
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:Error"],"status":"400","detail":"flat"}""",
        $$"""[{"method":"PUT","status":"200","response":{{Resource}}}]""",
        "\"200\"",
    ];

    [Theory]
    [MemberData(nameof(CompletionsInAnotherShape))]
    public async Task VerifyAsync_CompletionInAnotherShape_RejectsWithBadRequest(
        string completion
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(completion, signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, null), (rejection.Status, rejection.ScimType));
        Assert.Equal("Invalid security event token.", rejection.Message);
    }

    [Theory]
    [InlineData($$"""{"method":"PUT","status":"200","response":{{Resource}}}""", "200")]
    [InlineData("""{"method":"PUT","status":"200"}""", "200")]
    [InlineData("""{"method":"DELETE","status":"204"}""", "204")]
    [InlineData($$"""{"method":"PATCH","status":"400","response":{{Error}}}""", "400")]
    public async Task VerifyAsync_CompletionInTheSingleOperationShape_ReturnsItsStatusAsAString(
        string completion,
        string status
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(completion, signing);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key);

        // Assert
        Assert.Equal(
            status,
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(CompletionsInAnotherShape))]
    public void Sign_CompletionInAnotherShape_ThrowsArgumentException(
        string completion
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = new JsonObject { [ScimEventUris.AsyncResponse] = JsonNode.Parse(completion) };

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            "transaction",
            "/Users/1",
            events,
            s_issuedAt,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    private static string SignIndependently(
        string completion,
        SigningCredentials signing
    )
    {
        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "receiver",
            ["txn"] = "transaction",
            ["jti"] = "fixture",
            ["iat"] = 1,
            ["sub_id"] = new JsonObject
            {
                ["format"] = "scim",
                ["uri"] = "/Users/1",
                ["id"] = "1",
            },
            ["events"] = new JsonObject { [ScimEventUris.AsyncResponse] = JsonNode.Parse(completion) },
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }
}
