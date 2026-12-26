using System.Security.Cryptography;
using System.Text;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimSetNullAudienceTests
{
    private static readonly DateTimeOffset s_now = DateTimeOffset.UnixEpoch.AddSeconds(10);

    [Fact]
    public void VerifyAsync_NullAudienceBesideTheReceiver_AcceptsTheToken()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, """[null,"audience"]""");

        // Act
        var claims = ScimSetCodec.Verify(token, "issuer", "audience", key, eventPolicy: Policy());

        // Assert
        Assert.Equal(
            "one",
            claims
                .GetProperty("jti")
                .GetString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    public void VerifyAsync_OnlyNullAudiences_RejectsWithInvalidAudience(
        string audience
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, audience);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "audience",
            key,
            eventPolicy: Policy()));

        // Assert
        var rejected = Assert.IsType<ScimSetValidationException>(error);
        Assert.Equal("invalid_audience", rejected.ErrorCode);
    }

    [Fact]
    public void VerifyAsync_NoAudienceFromAnIssuerOfOneReceiver_AcceptsTheToken()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, null);

        // Act
        var claims = ScimSetCodec.Verify(
            token,
            "issuer",
            "audience",
            key,
            eventPolicy: Policy(singleAudienceIssuer: true));

        // Assert
        Assert.False(claims.TryGetProperty("aud", out _));
    }

    [Fact]
    public void VerifyAsync_NoAudienceByDefault_RejectsTheToken()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, null);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            token,
            "issuer",
            "audience",
            key,
            eventPolicy: Policy()));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static ScimSetEventPolicy Policy(
        bool singleAudienceIssuer = false
    ) => new()
    {
        Clock = new ReceiverClock(),
        ClockSkew = TimeSpan.FromSeconds(1),
        SingleAudienceIssuer = singleAudienceIssuer,
    };

    private static string Sign(
        ECDsa signer,
        string? audience
    )
    {
        var header = Base64UrlEncoder.Encode("""{"alg":"ES256","typ":"secevent+jwt"}""");
        var claims = """{"iss":"issuer","""
            + (audience is null
                ? string.Empty
                : $"\"aud\":{audience},")
            + """ "jti":"one","sub_id":{"format":"scim","uri":"/Users/1"},"events":"""
            + """{"urn:ietf:params:scim:event:feed:add":{}},"iat":10,"toe":9,"nbf":9,"exp":11}""";

        var signingInput = header + "." + Base64UrlEncoder.Encode(claims);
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
