using System.Security.Cryptography;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimSetEnvelopeTests
{
    [Fact]
    public void VerifyAsync_EmptyToken_RejectsWithBadRequest()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify("", "issuer", "receiver", key));

        // Assert
        AssertRejected(error);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void VerifyAsync_TokenAroundTheSizeLimit_RejectsOnlyTheLongerOne(
        int excess,
        bool rejected
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = SignIndependently(Claims(), new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "receiver",
            key,
            maxBytes: token.Length - excess));

        // Assert
        Assert.Equal(rejected, error is ScimProtocolException { Status: 400 });
    }

    // WHY: A policy that names no signature algorithm must not turn the check of the signature off.
    // https://www.rfc-editor.org/rfc/rfc8725#section-3.2
    [Fact]
    public void VerifyAsync_AlgorithmNoneConfigured_RejectsWithBadRequest()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = SignRaw(
            new JsonObject
            {
                ["alg"] = "none",
                ["typ"] = "secevent+jwt",
            },
            signer);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "receiver",
            key,
            SecurityAlgorithms.None));

        // Assert
        AssertRejected(error);
    }

    [Theory]
    [InlineData("id", "1")]
    [InlineData("externalId", "1")]
    [InlineData("externalId", "\"\"")]
    public void VerifyAsync_SubjectIdentifierWithoutAStringValue_RejectsWithBadRequest(
        string name,
        string json
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        Assert
            .IsType<JsonObject>(claims["sub_id"])[name] = JsonNode.Parse(json);

        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "receiver", key));

        // Assert
        AssertRejected(error);
    }

    [Fact]
    public void Sign_EmptyTransactionIdentifier_ThrowsArgumentException()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            "",
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            s_issued,
            signing));

        // Assert
        Assert.Equal(
            "transactionId",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }
}
