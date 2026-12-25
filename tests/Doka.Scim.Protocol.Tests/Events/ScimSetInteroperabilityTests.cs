using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

/// <summary>
/// Signature algorithms a host may agree on, and the exchange of encrypted tokens with another implementation.
/// </summary>
public sealed class ScimSetInteroperabilityTests
{
    private const string Issuer = ScimSetVectors.Issuer;
    private const string Audience = ScimSetVectors.Audience;

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha256)]
    [InlineData(SecurityAlgorithms.RsaSha384)]
    [InlineData(SecurityAlgorithms.RsaSha512)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha384)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha512)]
    [InlineData(SecurityAlgorithms.EcdsaSha256)]
    [InlineData(SecurityAlgorithms.EcdsaSha384)]
    [InlineData(SecurityAlgorithms.EcdsaSha512)]
    public void Verify_TokenSignedWithTheAgreedAlgorithm_ReturnsTheClaims(
        string algorithm
    )
    {
        // Arrange
        using var signer = new Signer(algorithm);
        var token = Sign(new SigningCredentials(signer.Key, algorithm));

        // Act
        var claims = ScimSetCodec.Verify(token, Issuer, Audience, signer.Key, algorithm);

        // Assert
        Assert.Equal(
            Issuer,
            claims
                .GetProperty("iss")
                .GetString());
    }

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSsaPssSha256)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSha256)]
    public void Verify_OtherAlgorithmOfTheSameKey_Rejects(
        string used,
        string agreed
    )
    {
        // Arrange
        using var signer = new Signer(used);
        var key = signer.Key;
        var token = Sign(new SigningCredentials(key, used));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(token, Issuer, Audience, key, agreed));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha256)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256)]
    public void Verify_SignatureOverAChangedClaim_Rejects(
        string algorithm
    )
    {
        // Arrange
        using var signer = new Signer(algorithm);
        var key = signer.Key;
        var parts = Sign(new SigningCredentials(key, algorithm))
            .Split('.');

        var claims = Base64UrlEncoder.Decode(parts[1]);
        parts[1] = Base64UrlEncoder.Encode(claims.Replace("/Users/1", "/Users/2", StringComparison.Ordinal));

        // Act
        var error = Record.Exception(() => ScimSetCodec.Verify(
            string.Join('.', parts),
            Issuer,
            Audience,
            key,
            algorithm));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    // WHY: RFC 7515 section 4.1.11 requires the rejection of a token whose critical extension the receiver does not
    // understand, even if the signature is valid.
    [Fact]
    public void Verify_ValidSignatureWithAnUnknownCriticalHeader_Rejects()
    {
        // Arrange
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key);
        var claims = Sign(new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256))
            .Split('.')[1];

        var token = SignRaw(
            key,
            """{"alg":"RS256","typ":"secevent+jwt","crit":["urn:example:rule"],"urn:example:rule":true}""",
            claims);

        // Act
        var error = Record.Exception(() => Verify(token, signingKey));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Fact]
    public void Verify_SameHeaderWithoutTheCriticalMember_ReturnsTheClaims()
    {
        // Arrange
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key);
        var claims = Sign(new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256))
            .Split('.')[1];

        var token = SignRaw(key, """{"alg":"RS256","typ":"secevent+jwt","urn:example:rule":true}""", claims);

        // Act
        var verified = Verify(token, signingKey);

        // Assert
        Assert.Equal(JsonValueKind.Object, verified.ValueKind);
    }

    [Fact]
    public void Verify_TokenSignedByAnotherImplementation_ReturnsTheClaims()
    {
        // Arrange
        using var vectors = new ScimSetVectors();

        // Act
        var claims = ScimSetCodec.Verify(vectors.Signed, Issuer, Audience, vectors.SigningKey);

        // Assert
        Assert.Equal(
            "vector-1",
            claims
                .GetProperty("jti")
                .GetString());
    }

    [Theory]
    [InlineData(ScimSetEncryptionProfile.RsaCbc)]
    [InlineData(ScimSetEncryptionProfile.RsaGcm)]
    [InlineData(ScimSetEncryptionProfile.EcdhGcm)]
    public void Verify_TokenEncryptedByAnotherImplementation_ReturnsTheClaims(
        ScimSetEncryptionProfile profile
    )
    {
        // Arrange
        using var vectors = new ScimSetVectors();

        // Act
        var claims = vectors
            .Bind(profile)
            .Verify(vectors.Encrypted(profile.ToString()), Issuer, Audience, vectors.SigningKey);

        // Assert
        Assert.Equal(
            "vector-1",
            claims
                .GetProperty("jti")
                .GetString());
    }

    [Theory]
    [InlineData(ScimSetEncryptionProfile.RsaCbc)]
    [InlineData(ScimSetEncryptionProfile.RsaGcm)]
    [InlineData(ScimSetEncryptionProfile.EcdhGcm)]
    public void Encrypt_SignedToken_IsReadableWithThePrimitivesOfTheSpecificationAlone(
        ScimSetEncryptionProfile profile
    )
    {
        // Arrange
        using var vectors = new ScimSetVectors();

        // Act
        var token = vectors
            .Bind(profile)
            .Encrypt(vectors.Signed);

        // Assert
        Assert.Equal(vectors.Signed, vectors.Decrypt(token));
    }

    // WHY: Every token below is valid for the recipient key; only the agreement on alg and enc differs.
    [Theory]
    [InlineData("RsaGcm", ScimSetEncryptionProfile.RsaCbc)]
    [InlineData("RsaCbc", ScimSetEncryptionProfile.RsaGcm)]
    [InlineData("RsaCbc128", ScimSetEncryptionProfile.RsaCbc)]
    [InlineData("RsaOaepSha1", ScimSetEncryptionProfile.RsaGcm)]
    [InlineData("EcdhCbc", ScimSetEncryptionProfile.EcdhGcm)]
    public void Verify_EncryptionOutsideTheAgreedProfile_Rejects(
        string vector,
        ScimSetEncryptionProfile agreed
    )
    {
        // Arrange
        using var vectors = new ScimSetVectors();
        var (token, key) = (vectors.Encrypted(vector), vectors.SigningKey);
        var binding = vectors.Bind(agreed);

        // Act
        var error = Record.Exception(() => binding.Verify(token, Issuer, Audience, key));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static JsonElement Verify(
        string token,
        SecurityKey key
    ) => ScimSetCodec.Verify(token, Issuer, Audience, key, SecurityAlgorithms.RsaSha256);

    private static string Sign(
        SigningCredentials credentials
    ) => ScimSetCodec.Sign(
        Issuer,
        Audience,
        "transaction",
        "/Users/1",
        new JsonObject { [ScimEventUris.Delete] = new JsonObject() },
        DateTimeOffset.UnixEpoch,
        credentials);

    private static string SignRaw(
        RSA key,
        string header,
        string claims
    )
    {
        var signed = Base64UrlEncoder.Encode(header) + "." + claims;

        return signed
            + "."
            + Base64UrlEncoder.Encode(
                key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    /// <summary>A key pair that fits a signature algorithm.</summary>
    private sealed class Signer : IDisposable
    {
        private readonly AsymmetricAlgorithm _pair;

        internal Signer(
            string algorithm
        )
        {
            switch (algorithm)
            {
                case SecurityAlgorithms.EcdsaSha256:
                    (_pair, Key) = Create(ECCurve.NamedCurves.nistP256);
                    break;
                case SecurityAlgorithms.EcdsaSha384:
                    (_pair, Key) = Create(ECCurve.NamedCurves.nistP384);
                    break;
                case SecurityAlgorithms.EcdsaSha512:
                    (_pair, Key) = Create(ECCurve.NamedCurves.nistP521);
                    break;
                default:
                    var rsa = RSA.Create(2048);
                    (_pair, Key) = (rsa, new RsaSecurityKey(rsa));
                    break;
            }
        }

        internal SecurityKey Key { get; }

        public void Dispose() => _pair.Dispose();

        private static (AsymmetricAlgorithm Pair, SecurityKey Key) Create(
            ECCurve curve
        )
        {
            var pair = ECDsa.Create(curve);

            return (pair, new ECDsaSecurityKey(pair));
        }
    }
}
