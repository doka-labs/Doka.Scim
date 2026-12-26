using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

/// <summary>A host may dispose a key after use and load the same key again for the next token.</summary>
public sealed class ScimSetReloadedKeyTests
{
    [Fact]
    public void Verify_SameKeyLoadedAgainAfterItsDisposal_ReturnsTheClaims()
    {
        // Arrange
        using var pair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var stored = pair.ExportParameters(true);
        var token = Sign(new ECDsaSecurityKey(pair));
        Verify(token, stored);

        // Act
        var claims = Verify(token, stored);

        // Assert
        Assert.Equal(
            "issuer",
            claims
                .GetProperty("iss")
                .GetString());
    }

    [Fact]
    public void Sign_SameKeyLoadedAgainAfterItsDisposal_ReturnsAValidToken()
    {
        // Arrange
        using var pair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var stored = pair.ExportParameters(true);
        using (var first = ECDsa.Create(stored))
        {
            Sign(new ECDsaSecurityKey(first));
        }

        using var second = ECDsa.Create(stored);

        // Act
        var token = Sign(new ECDsaSecurityKey(second));

        // Assert
        Assert.True(
            pair.VerifyData(
                Encoding.ASCII.GetBytes(token[..token.LastIndexOf('.')]),
                Base64UrlEncoder.DecodeBytes(token[(token.LastIndexOf('.') + 1)..]),
                HashAlgorithmName.SHA256));

        Verify(token, stored);
    }

    private static string Sign(
        ECDsaSecurityKey key
    ) => ScimSetCodec.Sign(
        "issuer",
        "audience",
        "txn",
        "/Users/1",
        ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
        DateTimeOffset.UtcNow,
        new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

    private static JsonElement Verify(
        string token,
        ECParameters stored
    )
    {
        using var key = ECDsa.Create(stored);

        return ScimSetCodec.Verify(token, "issuer", "audience", new ECDsaSecurityKey(key));
    }
}
