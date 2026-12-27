using System.Security.Cryptography;
using System.Text;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimSetNumericDateTests
{
    private const string EventHeader = """{"alg":"ES256","typ":"secevent+jwt"}""";

    private static readonly DateTimeOffset s_now = DateTimeOffset.UnixEpoch.AddTicks(105000000);

    private static readonly ScimSetEventPolicy s_policy = new()
    {
        Clock = new ReceiverClock(),
        ClockSkew = TimeSpan.Zero,
    };

    [Fact]
    public void VerifyAsync_PublisherTicksOnEitherSideOfTheEpoch_PreservesTheTicks()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var token = ScimSetCodec.Sign(
            "issuer",
            "audience",
            null,
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            s_now.AddTicks(1),
            DateTimeOffset.UnixEpoch.AddTicks(-1),
            new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var claims = ScimSetCodec.Verify(token, "issuer", "audience", key);

        // Assert
        Assert.Equal(
            10.5000001m,
            claims
                .GetProperty("iat")
                .GetDecimal());

        Assert.Equal(
            -0.0000001m,
            claims
                .GetProperty("toe")
                .GetDecimal());
    }

    [Theory]
    [InlineData(
        "-0.00000000000000001",
        "1025e-2",
        "0.10499999999999999999999999999999999999999999999e2",
        "1.05000000000000000000000000000000000000000000001e1")]
    [InlineData(
        "1e10000000000000000000000000000000",
        "-1e9999999999999999999999",
        "-1E+100000000000000000000000",
        "1e+999999999999999999999999")]
    [InlineData("-0E-100000000000", "0", "105e-1", "10.50000000000000000001")]
    public void VerifyAsync_SignedNumericLexemesInsideTheWindow_PreservesTheLexemes(
        string iat,
        string toe,
        string nbf,
        string exp
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, iat, toe, nbf, exp);

        // Act
        var value = ScimSetCodec.Verify(token, "issuer", "audience", key, eventPolicy: s_policy);

        // Assert
        Assert.Equal(
            iat,
            value
                .GetProperty("iat")
                .GetRawText());

        Assert.Equal(
            toe,
            value
                .GetProperty("toe")
                .GetRawText());

        Assert.Equal(
            nbf,
            value
                .GetProperty("nbf")
                .GetRawText());

        Assert.Equal(
            exp,
            value
                .GetProperty("exp")
                .GetRawText());
    }

    [Theory]
    [InlineData("\"1\"", "0", "1", "12")]
    [InlineData("1", "\"0\"", "1", "12")]
    [InlineData("1", "0", "\"1\"", "12")]
    [InlineData("1", "0", "1", "\"12\"")]
    [InlineData("1", "null", "1", "12")]
    [InlineData("NaN", "0", "1", "12")]
    [InlineData("1", "0", "1", "105e-1")]
    [InlineData("1", "0", "1", "10.4999999999999999999999999999999999999")]
    [InlineData("1", "0", "10.5000000000000000000000000000000000001", "11")]
    public void VerifyAsync_WrongTypeOrOutOfWindowDate_ThrowsScimProtocolException(
        string iat,
        string toe,
        string nbf,
        string exp
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, iat, toe, nbf, exp);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "audience",
            key,
            eventPolicy: s_policy));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Fact]
    public void VerifyAsync_ExpirationBeforeNotBeforeInsideTheSkew_ThrowsScimProtocolException()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var skew = Skew();
        var inverted = Sign(signer, "10.1", "10.1", "10.5555555555555555555556", "10.5555555555555555555555");

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(inverted, "issuer", "audience", key, eventPolicy: skew));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Fact]
    public void VerifyAsync_WindowInsideTheSkew_DoesNotThrow()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var skew = Skew();
        var token = SignInsideTheSkew(signer);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "audience", key, eventPolicy: skew));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void VerifyAsync_ClaimsChangedAfterSigning_RejectsWithInvalidKey()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var skew = Skew();
        var parts = SignInsideTheSkew(signer)
            .Split('.');

        parts[1] = Base64UrlEncoder.Encode(
            Base64UrlEncoder
                .Decode(parts[1])
                .Replace("10.71", "10.72", StringComparison.Ordinal));

        var tampered = string.Join('.', parts);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(tampered, "issuer", "audience", key, eventPolicy: skew));

        // Assert
        var forged = Assert.IsType<ScimSetValidationException>(error);
        Assert.Equal("invalid_key", forged.ErrorCode);
    }

    // WHY: A token of the same issuer and key that was issued for another purpose must not count as an event.
    // https://www.rfc-editor.org/rfc/rfc8417#section-5.5
    [Theory]
    [InlineData("""{"alg":"ES256"}""")]
    [InlineData("""{"alg":"ES256","typ":"JWT"}""")]
    [InlineData("""{"alg":"ES256","typ":"at+jwt"}""")]
    public void VerifyAsync_TokenOfAnotherType_IsRejectedAsInvalid(
        string header
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var skew = Skew();
        var token = SignInsideTheSkew(signer, header);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "audience", key, eventPolicy: skew));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public void VerifyAsync_AnotherVerificationKey_RejectsWithInvalidKey()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var otherKey = new ECDsaSecurityKey(other);
        var skew = Skew();
        var token = SignInsideTheSkew(signer);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "audience",
            otherKey,
            eventPolicy: skew));

        // Assert
        var wrongKey = Assert.IsType<ScimSetValidationException>(error);
        Assert.Equal("invalid_key", wrongKey.ErrorCode);
    }

    [Fact]
    public void VerifyAsync_AnotherIssuer_RejectsWithInvalidIssuer()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var skew = Skew();
        var token = SignInsideTheSkew(signer);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "other", "audience", key, eventPolicy: skew));

        // Assert
        var wrongIssuer = Assert.IsType<ScimSetValidationException>(error);
        Assert.Equal("invalid_issuer", wrongIssuer.ErrorCode);
    }

    [Fact]
    public void VerifyAsync_AnotherAudience_RejectsWithInvalidAudience()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var skew = Skew();
        var token = SignInsideTheSkew(signer);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "other", key, eventPolicy: skew));

        // Assert
        var wrongAudience = Assert.IsType<ScimSetValidationException>(error);
        Assert.Equal("invalid_audience", wrongAudience.ErrorCode);
    }

    [Fact]
    public void VerifyAsync_ExpirationUnderAProfileForbiddingIt_ThrowsScimProtocolException()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = SignInsideTheSkew(signer);
        var profile = new ScimSetEventPolicy
        {
            Clock = new ReceiverClock(),
            ForbidExpiration = true,
        };

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, "issuer", "audience", key, eventPolicy: profile));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static ScimSetEventPolicy Skew() => new()
    {
        Clock = new ReceiverClock(),
        ClockSkew = TimeSpan.FromSeconds(1),
    };

    private static string SignInsideTheSkew(
        ECDsa signer,
        string header = EventHeader
    ) => Sign(signer, "10.1", "9", "10.71", "11.1", header);

    private static string Sign(
        ECDsa signer,
        string issued,
        string occurred,
        string start,
        string expires,
        string header = EventHeader
    )
    {
        var claims =
            """{"iss":"issuer","aud":"audience","jti":"one","sub_id":{"format":"scim","uri":"/Users/1"},"events":"""
            + """{"urn:ietf:params:scim:event:feed:add":{}},"iat":"""
            + issued
            + ",\"toe\":"
            + occurred
            + ",\"nbf\":"
            + start
            + ",\"exp\":"
            + expires
            + "}";

        var signingInput = Base64UrlEncoder.Encode(header) + "." + Base64UrlEncoder.Encode(claims);
        var signature = signer.SignData(
            Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        return signingInput + "." + Base64UrlEncoder.Encode(signature);
    }

    private sealed class ReceiverClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => s_now;
    }
}
