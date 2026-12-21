using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimSetNullAudienceTests
{
    private static readonly DateTimeOffset s_now = DateTimeOffset.UnixEpoch.AddSeconds(10);

    [Fact]
    public async Task VerifyAsync_NullAudienceBesideTheReceiver_AcceptsTheToken()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, """[null,"audience"]""");

        // Act
        var claims = await ScimSetCodec.VerifyAsync(token, "issuer", "audience", key, eventPolicy: Policy());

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
    public async Task VerifyAsync_OnlyNullAudiences_RejectsWithInvalidAudience(
        string audience
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(signer, audience);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "audience",
            key,
            eventPolicy: Policy()));

        // Assert
        var rejected = Assert.IsType<ScimSetValidationException>(error);
        Assert.Equal("invalid_audience", rejected.ErrorCode);
    }

    private static ScimSetEventPolicy Policy() => new()
    {
        Clock = new ReceiverClock(),
        ClockSkew = TimeSpan.FromSeconds(1),
    };

    private static string Sign(
        ECDsa signer,
        string audience
    )
    {
        var header = Base64UrlEncoder.Encode("""{"alg":"ES256","typ":"secevent+jwt"}""");
        var claims = """{"iss":"issuer","aud":"""
            + audience
            + ""","jti":"one","sub_id":{"format":"scim","uri":"/Users/1"},"events":"""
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
