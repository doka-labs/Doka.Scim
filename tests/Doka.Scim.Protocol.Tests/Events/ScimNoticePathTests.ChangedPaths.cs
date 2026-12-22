using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimNoticePathTests
{
    private const string Prefix = "urn:ietf:params:scim:event:prov:";

    [Theory]
    [InlineData("PATCH", "patch", "members[value eq \"fixture\"].$ref")]
    [InlineData("PUT", "put", "urn:custom:profile:members.$ref")]
    [InlineData("POST", "create", "customLocal")]
    [InlineData("PATCH", "patch", null)]
    public void Provisioning_ValidChangedPaths_ReturnsTheNoticeAndFullEvents(
        string method,
        string action,
        string? path
    )
    {
        // Arrange
        var paths = Paths(path);
        var events = Events(
            method,
            action,
            method == "POST"
                ? ["id", .. paths]
                : paths);

        // Act
        var provisioned = ScimSecurityEvents.Provisioning(method, paths, Full(method));

        // Assert
        Assert.True(JsonNode.DeepEquals(events, provisioned));
    }

    [Fact]
    public void Provisioning_CreateNoticeThatAlreadyNamesTheId_NamesItOnce()
    {
        // Act
        var events = ScimSecurityEvents.Provisioning("POST", ["userName", "id"], null);

        // Assert
        var expected = new JsonObject
        {
            [Prefix + "create:notice"] = new JsonObject { ["attributes"] = new JsonArray("userName", "id") },
        };

        Assert.True(JsonNode.DeepEquals(expected, events));
    }

    [Theory]
    [InlineData("PATCH", "patch", "members[value eq \"fixture\"].$ref")]
    [InlineData("PUT", "put", "urn:custom:profile:members.$ref")]
    [InlineData("POST", "create", "customLocal")]
    [InlineData("PATCH", "patch", null)]
    public async Task VerifyAsync_ValidChangedPathsSignedByTheCodec_ReturnsThePaths(
        string method,
        string action,
        string? path
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var paths = Paths(path);
        var token = Sign(Events(method, action, paths), signing);

        // Act
        var verified = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key);

        // Assert
        Assert.Equal(
            paths,
            verified
                .GetProperty("events")
                .GetProperty(Prefix + action + ":notice")
                .GetProperty("attributes")
                .EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Theory]
    [InlineData("PATCH", "patch", "members[value eq \"fixture\"].$ref")]
    [InlineData("PUT", "put", "urn:custom:profile:members.$ref")]
    [InlineData("POST", "create", "customLocal")]
    [InlineData("PATCH", "patch", null)]
    public async Task VerifyAsync_ValidChangedPathsSignedIndependently_ReturnsThePaths(
        string method,
        string action,
        string? path
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var paths = Paths(path);
        var token = SignIndependently(Events(method, action, paths), signing);

        // Act
        var verified = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key);

        // Assert
        Assert.Equal(
            paths,
            verified
                .GetProperty("events")
                .GetProperty(Prefix + action + ":notice")
                .GetProperty("attributes")
                .EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Theory]
    [InlineData("POST", "private fixture")]
    [InlineData("PUT", "custom..name")]
    [InlineData("PATCH", "members[value eq].$ref")]
    public void Provisioning_InvalidChangedPathBesideAValidCompanion_ThrowsWithoutEchoingThePath(
        string method,
        string path
    )
    {
        // Arrange
        var paths = Paths(path);
        var full = Full(method);

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Provisioning(method, paths, full));

        // Assert
        var constructed = Assert.IsType<ArgumentException>(error);
        Assert.DoesNotContain(path, constructed.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PATCH", "")]
    public void Provisioning_EmptyChangedPathBesideAValidCompanion_ThrowsArgumentException(
        string method,
        string path
    )
    {
        // Arrange
        var paths = Paths(path);
        var full = Full(method);

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Provisioning(method, paths, full));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("POST", "create", "private fixture")]
    [InlineData("PUT", "put", "custom..name")]
    [InlineData("PATCH", "patch", "members[value eq].$ref")]
    public void Sign_InvalidChangedPathBesideAValidCompanion_ThrowsWithoutEchoingThePath(
        string method,
        string action,
        string path
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = Events(method, action, Paths(path));

        // Act
        var error = Record.Exception(() => Sign(events, signing));

        // Assert
        var signed = Assert.IsType<ArgumentException>(error);
        Assert.DoesNotContain(path, signed.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PATCH", "patch", "")]
    public void Sign_EmptyChangedPathBesideAValidCompanion_ThrowsArgumentException(
        string method,
        string action,
        string path
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = Events(method, action, Paths(path));

        // Act
        var error = Record.Exception(() => Sign(events, signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("POST", "create", "private fixture")]
    [InlineData("PUT", "put", "custom..name")]
    [InlineData("PATCH", "patch", "members[value eq].$ref")]
    public async Task VerifyAsync_InvalidChangedPathBesideAValidCompanion_ThrowsWithoutEchoingThePath(
        string method,
        string action,
        string path
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(Events(method, action, Paths(path)), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.DoesNotContain(path, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PATCH", "patch", "")]
    public async Task VerifyAsync_EmptyChangedPathBesideAValidCompanion_ThrowsScimProtocolException(
        string method,
        string action,
        string path
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(Events(method, action, Paths(path)), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static string[] Paths(
        string? path
    ) => path is null
        ? []
        : ["name.familyName", path];

    private static JsonObject Full(
        string method
    ) => method == "PATCH"
        ? Assert
            .IsType<JsonNode>(
                JsonNode.Parse(
                    """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                    + """{"op":"remove","path":"name.familyName"}]}"""),
                exactMatch: false)
            .AsObject()
        : new JsonObject
        {
            ["schemas"] = new JsonArray("urn:custom:record"),
            ["id"] = "subject",
        };

    private static JsonObject Events(
        string method,
        string action,
        string[] paths
    ) => new()
    {
        [Prefix + action + ":notice"] = new JsonObject { ["attributes"] = JsonSerializer.SerializeToNode(paths) },
        [Prefix + action + ":full"] = new JsonObject { ["data"] = Full(method) },
    };

    private static string Sign(
        JsonObject events,
        SigningCredentials signing
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        null,
        "/Custom/subject",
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
                ["uri"] = "/Custom/subject",
            },
            ["events"] = events,
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }
}
