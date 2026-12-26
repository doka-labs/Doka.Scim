using System.Security.Cryptography;
using System.Text;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimSetEnvelopeTests
{
    private const string PatchNotice = "urn:ietf:params:scim:event:prov:patch:notice";

    private const string Deactivate = "urn:ietf:params:scim:event:prov:deactivate";

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha256)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256)]
    public void VerifyAsync_ConfiguredRsaAlgorithm_AcceptsTheToken(
        string algorithm
    )
    {
        // Arrange
        using var signer = RSA.Create(2048);
        var key = new RsaSecurityKey(signer);
        var token = SignIndependently(Claims(), new SigningCredentials(key, algorithm));

        // Act
        var claims = ScimSetCodec.Verify(token, "issuer", "receiver", key, algorithm);

        // Assert
        Assert.Equal("fixture", Text(claims, "jti"));
    }

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha256)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256)]
    public void Sign_ConfiguredRsaAlgorithm_NamesTheAlgorithmInTheHeader(
        string algorithm
    )
    {
        // Arrange
        using var signer = RSA.Create(2048);
        var signing = new SigningCredentials(new RsaSecurityKey(signer), algorithm);

        // Act
        var token = ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            s_issued,
            signing);

        // Assert
        Assert.Equal(algorithm, new JsonWebToken(token).Alg);
    }

    // WHY: The signature of each token is valid for the algorithm its header names. The verifier decides the
    // algorithm by its configuration, never by the header.
    // https://www.rfc-editor.org/rfc/rfc8725#section-3.1
    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSsaPssSha256)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSha256)]
    [InlineData(SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha256)]
    public void VerifyAsync_HeaderNamesAnotherAlgorithmThanConfigured_RejectsWithBadRequest(
        string used,
        string configured
    )
    {
        // Arrange
        using var signer = RSA.Create(2048);
        var key = new RsaSecurityKey(signer);
        var token = SignIndependently(Claims(), new SigningCredentials(key, used));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "receiver", key, configured));

        // Assert
        AssertRejected(error);
    }

    // WHY: The recipient understands no extension, so it must reject a token that marks one as critical, even one
    // whose signature is valid.
    // https://www.rfc-editor.org/rfc/rfc7515#section-4.1.11
    [Theory]
    [InlineData("exp")]
    [InlineData("urn:example:extension")]
    public void VerifyAsync_CriticalHeaderParameter_RejectsWithBadRequest(
        string name
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = SignRaw(
            new JsonObject
            {
                ["alg"] = "ES256",
                ["typ"] = "secevent+jwt",
                ["crit"] = new JsonArray(name),
                [name] = 1,
            },
            signer);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "receiver", key));

        // Assert
        AssertRejected(error);
    }

    [Fact]
    public void VerifyAsync_SameHeaderWithoutACriticalParameter_AcceptsTheToken()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = SignRaw(
            new JsonObject
            {
                ["alg"] = "ES256",
                ["typ"] = "secevent+jwt",
                ["urn:example:extension"] = 1,
            },
            signer);

        // Act
        var claims = ScimSetCodec.Verify(token, "issuer", "receiver", key);

        // Assert
        Assert.Equal("fixture", Text(claims, "jti"));
    }

    [Fact]
    public void VerifyAsync_AudienceMissingFromASingleAudienceIssuer_AcceptsTheToken()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        claims.Remove("aud");
        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var verified = ScimSetCodec.Verify(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: new ScimSetEventPolicy { SingleAudienceIssuer = true });

        // Assert
        Assert.Equal("fixture", Text(verified, "jti"));
    }

    [Fact]
    public void VerifyAsync_AudienceMissingWithoutTheAgreement_RejectsWithBadRequest()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        claims.Remove("aud");
        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "receiver", key));

        // Assert
        AssertRejected(error);
    }

    [Fact]
    public void VerifyAsync_OtherAudienceFromASingleAudienceIssuer_RejectsWithInvalidAudience()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        claims["aud"] = "another";
        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: new ScimSetEventPolicy { SingleAudienceIssuer = true }));

        // Assert
        Assert.Equal(
            "invalid_audience",
            Assert.IsType<ScimSetValidationException>(error)
                .ErrorCode);
    }

    [Fact]
    public void VerifyAsync_TwoKnownEventsOfOneTransaction_ReturnsBothEvents()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        claims["txn"] = "transaction";
        claims["events"] = new JsonObject
        {
            [PatchNotice] = new JsonObject { ["attributes"] = new JsonArray("active") },
            [Deactivate] = new JsonObject(),
        };

        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var verified = ScimSetCodec.Verify(token, "issuer", "receiver", key);

        // Assert
        Assert.Equal(
            [PatchNotice, Deactivate],
            verified
                .GetProperty("events")
                .EnumerateObject()
                .Select(member => member.Name)
                .ToArray());
    }

    private static void AssertRejected(
        Exception? error
    )
    {
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, null), (rejection.Status, rejection.ScimType));
        Assert.Equal("Invalid security event token.", rejection.Message);
    }

    /// <summary>Signs the claims under exactly the given header, which the token library would not write.</summary>
    private static string SignRaw(
        JsonObject header,
        ECDsa signer
    )
    {
        var content = Base64UrlEncoder.Encode(header.ToJsonString())
            + "."
            + Base64UrlEncoder.Encode(
                Claims()
                    .ToJsonString());

        return content
            + "."
            + Base64UrlEncoder.Encode(signer.SignData(Encoding.ASCII.GetBytes(content), HashAlgorithmName.SHA256));
    }
}
