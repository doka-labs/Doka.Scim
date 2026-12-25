using System.Security.Cryptography;
using System.Text.Json;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimSetEnvelopeTests
{
    private const string FeedAdd = "urn:ietf:params:scim:event:feed:add";

    private const string UnknownEvent = "urn:example:params:event:supplement";

    private static readonly DateTimeOffset s_issued = DateTimeOffset.FromUnixTimeSeconds(1458496404);

    public static TheoryData<string> ClaimsOutsideTheProfile =>
    [
        "sub beside sub_id",
        "sub instead of sub_id",
        "format other than scim",
        "format missing",
        "uri missing",
        "absolute uri",
        "uri without leading slash",
        "uri with a non-ASCII character",
        "events empty",
        "events missing",
        "jti missing",
        "iat missing",
    ];

    [Fact]
    public void Sign_ProvisioningEvent_CarriesTheRegisteredClaimsBesideTheScimSubject()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.Provisioning("PUT", ["userName", "emails"], null);

        // Act
        var token = ScimSetCodec.Sign(
            "issuer",
            "receiver",
            "transaction",
            "/Users/1",
            events,
            s_issued,
            signing);

        // Assert
        using var payload = JsonDocument.Parse(
            Base64UrlEncoder.DecodeBytes(
                token
                    .Split('.')[1]));

        var claims = payload.RootElement;
        Assert.Equal("issuer", Text(claims, "iss"));
        Assert.Equal("receiver", Text(claims, "aud"));
        Assert.Equal(
            1458496404m,
            claims
                .GetProperty("iat")
                .GetDecimal());

        Assert.Matches("^[0-9a-f]{32}$", Text(claims, "jti"));
        Assert.Equal("transaction", Text(claims, "txn"));
        Assert.False(claims.TryGetProperty("sub", out _));
        var subject = claims.GetProperty("sub_id");
        Assert.Equal(
            ["format", "uri"],
            subject
                .EnumerateObject()
                .Select(member => member.Name)
                .ToArray());

        Assert.Equal("scim", Text(subject, "format"));
        Assert.Equal("/Users/1", Text(subject, "uri"));
        var entry = Assert.Single(
            claims
                .GetProperty("events")
                .EnumerateObject());

        Assert.Equal("urn:ietf:params:scim:event:prov:put:notice", entry.Name);
        Assert.False(entry.Value.TryGetProperty("sub_id", out _));
    }

    [Fact]
    public void VerifyAsync_ScimSubjectInTheMainClaims_ReturnsTheSubjectUri()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = SignIndependently(Claims(), new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var claims = ScimSetCodec.Verify(token, "issuer", "receiver", key);

        // Assert
        Assert.Equal("/Users/1", Text(claims.GetProperty("sub_id"), "uri"));
    }

    [Theory]
    [MemberData(nameof(ClaimsOutsideTheProfile))]
    public void VerifyAsync_ClaimsOutsideTheScimEventProfile_RejectsWithBadRequest(
        string deviation
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Deviate(Claims(), deviation);
        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "receiver", key));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, null), (rejection.Status, rejection.ScimType));
        Assert.Equal("Invalid security event token.", rejection.Message);
    }

    [Theory]
    [InlineData("https://scim.example/Users/1")]
    [InlineData("//scim.example/Users/1")]
    [InlineData("Users/1")]
    [InlineData("")]
    public void Sign_SubjectUriOutsideTheRelativeResourcePath_ThrowsArgumentException(
        string uri
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.Transition(ScimEventUris.FeedAdd);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            uri,
            events,
            s_issued,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("urn:ietf:params:scim:event:prov:create notice")]
    [InlineData("/Events/feed/add")]
    [InlineData("urn:example:event:erg\u00e4nzung")]
    public void Sign_EventKeyThatIsNotAnAbsoluteUri_ThrowsArgumentException(
        string name
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.Transition(ScimEventUris.FeedAdd);
        events[name] = new JsonObject();

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/1",
            events,
            s_issued,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("urn:ietf:params:scim:event:custom:add")]
    [InlineData("urn:ietf:params:scim:event:Prov:create")]
    [InlineData("urn:ietf:params:scim:event:prov")]
    [InlineData("urn:ietf:params:scim:event:prov:")]
    [InlineData("URN:IETF:params:scim:event:custom:add")]
    public void Sign_ScimEventUriWithoutARegisteredClassAndAName_ThrowsArgumentException(
        string name
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = new JsonObject { [name] = new JsonObject() };

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/1",
            events,
            s_issued,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("urn:ietf:params:scim:event:misc:example")]
    [InlineData("urn:ietf:params:scim:event:prov:example:full")]
    [InlineData("urn:example:event:custom")]
    public void Sign_EventUriOfARegisteredClassOrAnotherNamespace_ReturnsAToken(
        string name
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = new JsonObject { [name] = new JsonObject() };

        // Act
        var token = ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/1",
            events,
            s_issued,
            signing);

        // Assert
        Assert.Contains(
            new JsonWebToken(token).Claims,
            claim => claim.Type == "events" && claim.Value.Contains(name, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("urn:ietf:params:scim:event:prov:create notice")]
    [InlineData("/Events/feed/add")]
    [InlineData("urn:example:event:erg\u00e4nzung")]
    public void VerifyAsync_EventKeyThatIsNotAnAbsoluteUri_RejectsWithBadRequest(
        string name
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        Assert
            .IsType<JsonNode>(claims["events"], exactMatch: false)[name] = new JsonObject();

        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));
        var agreement = new ScimSetEventPolicy { CanIgnoreSupplement = (_, _) => true };

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: agreement));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, null), (rejection.Status, rejection.ScimType));
        Assert.Equal("Invalid security event token.", rejection.Message);
    }

    [Fact]
    public void VerifyAsync_UnknownEventBesideAKnownEvent_RejectsWithBadRequest()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        Assert
            .IsType<JsonNode>(claims["events"], exactMatch: false)[UnknownEvent] = new JsonObject();

        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "receiver", key));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, null), (rejection.Status, rejection.ScimType));
    }

    [Fact]
    public void VerifyAsync_UnknownEventAgreedAsDispensable_AcceptsTheToken()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        Assert
            .IsType<JsonNode>(claims["events"], exactMatch: false)[UnknownEvent] = new JsonObject();

        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));
        var agreement = new ScimSetEventPolicy
        {
            CanIgnoreSupplement = (name, _) => string.Equals(name, UnknownEvent, StringComparison.Ordinal),
        };

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: agreement));

        // Assert
        Assert.Null(error);
    }

    private static JsonObject Claims() => new()
    {
        ["iss"] = "issuer",
        ["aud"] = "receiver",
        ["jti"] = "fixture",
        ["iat"] = 1458496404,
        ["sub_id"] = new JsonObject
        {
            ["format"] = "scim",
            ["uri"] = "/Users/1",
        },
        ["events"] = new JsonObject { [FeedAdd] = new JsonObject() },
    };

    private static JsonObject Deviate(
        JsonObject claims,
        string deviation
    )
    {
        var subject = Assert
            .IsType<JsonNode>(claims["sub_id"], exactMatch: false)
            .AsObject();

        switch (deviation)
        {
            case "sub beside sub_id":
                claims["sub"] = "/Users/1";
                break;
            case "sub instead of sub_id":
                claims.Remove("sub_id");
                claims["sub"] = "/Users/1";
                break;
            case "format other than scim":
                subject["format"] = "uri";
                break;
            case "format missing":
                subject.Remove("format");
                break;
            case "uri missing":
                subject.Remove("uri");
                break;
            case "absolute uri":
                subject["uri"] = "https://scim.example/Users/1";
                break;
            case "uri without leading slash":
                subject["uri"] = "Users/1";
                break;
            case "uri with a non-ASCII character":
                subject["uri"] = "/Users/\u00e4";
                break;
            case "events empty":
                claims["events"] = new JsonObject();
                break;
            case "events missing":
                claims.Remove("events");
                break;
            default:
                claims.Remove(
                    deviation
                        .Split(' ')[0]);

                break;
        }

        return claims;
    }

    private static string? Text(
        JsonElement container,
        string name
    ) => container
        .GetProperty(name)
        .GetString();

    private static string SignIndependently(
        JsonObject claims,
        SigningCredentials signing
    ) => new JsonWebTokenHandler().CreateToken(
        claims.ToJsonString(),
        signing,
        new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
}
