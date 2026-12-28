using System.Security.Cryptography;
using System.Text.Json;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

/// <summary>
/// Encrypted tokens that deviate from the agreed profile in one place. Another implementation encrypts them, and the
/// deviation is part of the authenticated header, so nothing but the checked rule can reject them.
/// </summary>
public sealed class ScimSetEncryptionRejectionTests
{
    private const string Issuer = "issuer";
    private const string Audience = "audience";
    private const string RsaKeys = "RSA-OAEP-256";
    private const string AgreedKeys = "ECDH-ES+A256KW";
    private const string Gcm = "A256GCM";

    [Theory]
    [InlineData(RsaKeys)]
    [InlineData(AgreedKeys)]
    public void Verify_TokenOfTheAgreedProfile_ReturnsTheClaims(
        string algorithm
    )
    {
        // Arrange
        using var exchange = new Exchange(algorithm);
        var token = exchange.Encrypt();

        // Act
        var claims = exchange.Verify(token);

        // Assert
        Assert.Equal(
            Issuer,
            claims
                .GetProperty("iss")
                .GetString());
    }

    [Theory]
    [InlineData(RsaKeys, "alg", "\"RSA-OAEP\"")]
    [InlineData(RsaKeys, "alg", "\"ECDH-ES+A256KW\"")]
    [InlineData(RsaKeys, "enc", "\"A128GCM\"")]
    [InlineData(RsaKeys, "cty", "\"JSON\"")]
    [InlineData(RsaKeys, "typ", "\"JWT\"")]
    [InlineData(RsaKeys, "zip", "\"DEF\"")]
    [InlineData(RsaKeys, "crit", "[\"exp\"]")]
    [InlineData(AgreedKeys, "alg", "\"ECDH-ES\"")]
    [InlineData(AgreedKeys, "alg", "\"RSA-OAEP-256\"")]
    [InlineData(AgreedKeys, "enc", "\"A128GCM\"")]
    [InlineData(AgreedKeys, "zip", "\"DEF\"")]
    [InlineData(AgreedKeys, "crit", "[\"exp\"]")]
    [InlineData(AgreedKeys, "epk", "null")]
    [InlineData(AgreedKeys, "epk", "\"key\"")]
    [InlineData(AgreedKeys, "apu", "null")]
    [InlineData(AgreedKeys, "apu", "5")]
    [InlineData(AgreedKeys, "apv", "null")]
    [InlineData(AgreedKeys, "apv", "{}")]
    public void Verify_HeaderOutsideTheProfile_RejectsTheToken(
        string algorithm,
        string name,
        string value
    )
    {
        // Arrange
        using var exchange = new Exchange(algorithm);
        var token = exchange.Encrypt(header => header[name] = JsonNode.Parse(value));

        // Act
        var error = exchange.Reject(token);

        // Assert
        AssertRejected(error);
    }

    [Theory]
    [InlineData("kty", "\"OKP\"")]
    [InlineData("kty", "null")]
    [InlineData("crv", "\"P-384\"")]
    [InlineData("crv", "null")]
    [InlineData("d", "\"AQ\"")]
    [InlineData("x", "\"AQ\"")]
    [InlineData("x", "null")]
    [InlineData("y", "\"AQ\"")]
    [InlineData("y", "null")]
    public void Verify_EphemeralKeyOutsideTheProfile_RejectsTheToken(
        string name,
        string value
    )
    {
        // Arrange
        using var exchange = new Exchange(AgreedKeys);
        var token = exchange.Encrypt(header => Assert
            .IsType<JsonObject>(header["epk"])[name] = JsonNode.Parse(value));

        // Act
        var error = exchange.Reject(token);

        // Assert
        AssertRejected(error);
    }

    [Fact]
    public void Verify_EphemeralKeyOffTheCurve_RejectsTheToken()
    {
        // Arrange
        using var exchange = new Exchange(AgreedKeys);
        var coordinate = Base64UrlEncoder.Encode(new byte[32]);
        var token = exchange.Encrypt(header =>
        {
            var point = Assert.IsType<JsonObject>(header["epk"]);
            point["x"] = coordinate;
            point["y"] = coordinate;
        });

        // Act
        var error = exchange.Reject(token);

        // Assert
        AssertRejected(error);
    }

    [Theory]
    [InlineData("apu")]
    [InlineData("apv")]
    public void Verify_PartyInformation_EntersTheKeyDerivation(
        string name
    )
    {
        // Arrange
        using var exchange = new Exchange(AgreedKeys);
        var token = exchange.Encrypt(header => header[name] = Base64UrlEncoder.Encode("party"));

        // Act
        var claims = exchange.Verify(token);

        // Assert
        Assert.Equal(
            Issuer,
            claims
                .GetProperty("iss")
                .GetString());
    }

    [Theory]
    [InlineData(RsaKeys, 16)]
    [InlineData(RsaKeys, 24)]
    [InlineData(AgreedKeys, 16)]
    [InlineData(AgreedKeys, 24)]
    public void Verify_ShorterContentKey_RejectsTheToken(
        string algorithm,
        int bytes
    )
    {
        // Arrange
        using var exchange = new Exchange(algorithm);
        var token = exchange.Encrypt(contentKeyBytes: bytes);

        // Act
        var error = exchange.Reject(token);

        // Assert
        AssertRejected(error);
    }

    [Theory]
    [InlineData(2, 8)]
    [InlineData(2, 16)]
    [InlineData(4, 12)]
    [InlineData(4, 17)]
    public void Verify_VectorOrTagOfAnotherLength_RejectsTheToken(
        int segment,
        int bytes
    )
    {
        // Arrange
        using var exchange = new Exchange(RsaKeys);
        var parts = exchange
            .Encrypt()
            .Split('.');

        var value = Base64UrlEncoder.DecodeBytes(parts[segment]);
        Array.Resize(ref value, bytes);
        parts[segment] = Base64UrlEncoder.Encode(value);

        // Act
        var error = exchange.Reject(string.Join('.', parts));

        // Assert
        AssertRejected(error);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Verify_ChangedSegment_RejectsTheToken(
        int segment
    )
    {
        // Arrange
        using var exchange = new Exchange(AgreedKeys);
        var parts = exchange
            .Encrypt()
            .Split('.');

        var value = Base64UrlEncoder.DecodeBytes(parts[segment]);
        value[0] ^= 1;
        parts[segment] = Base64UrlEncoder.Encode(value);

        // Act
        var error = exchange.Reject(string.Join('.', parts));

        // Assert
        AssertRejected(error);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void Verify_OtherNumberOfSegments_RejectsTheToken(
        int count
    )
    {
        // Arrange
        using var exchange = new Exchange(RsaKeys);
        var parts = exchange
            .Encrypt()
            .Split('.');

        var token = string.Join(
            '.',
            parts
                .Append("AQ")
                .Take(count));

        // Act
        var error = exchange.Reject(token);

        // Assert
        AssertRejected(error);
    }

    // WHY: The answer names no cause, because a sender could otherwise probe which check failed.
    private static void AssertRejected(
        Exception? error
    ) => Assert.Equal(
        "Invalid protected security event token.",
        Assert.IsType<ScimProtocolException>(error)
            .Message);

    /// <summary>The keys of one sender and one recipient that agreed on a key management algorithm.</summary>
    private sealed class Exchange : IDisposable
    {
        private readonly string _algorithm;
        private readonly ScimSetEncryption _binding;
        private readonly AsymmetricAlgorithm _recipient;
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly ECDsaSecurityKey _signingKey;

        internal Exchange(
            string algorithm
        )
        {
            _algorithm = algorithm;
            _signingKey = new ECDsaSecurityKey(_signer);
            if (algorithm == AgreedKeys)
            {
                var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                _recipient = key;
                _binding = new ScimSetEncryption(new ECDsaSecurityKey(key), ScimSetEncryptionProfile.EcdhGcm);
            }
            else
            {
                var key = RSA.Create(2048);
                _recipient = key;
                _binding = new ScimSetEncryption(new RsaSecurityKey(key), ScimSetEncryptionProfile.RsaGcm);
            }
        }

        public void Dispose()
        {
            _recipient.Dispose();
            _signer.Dispose();
        }

        internal string Encrypt(
            Action<JsonObject>? changeHeader = null,
            int? contentKeyBytes = null
        )
        {
            var signed = ScimSetCodec.Sign(
                Issuer,
                Audience,
                "txn",
                "/Users/1",
                ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
                DateTimeOffset.UtcNow,
                new SigningCredentials(_signingKey, SecurityAlgorithms.EcdsaSha256));

            return ScimIndependentJwe.Encrypt(signed, _recipient, _algorithm, Gcm, changeHeader, contentKeyBytes);
        }

        internal JsonElement Verify(
            string token
        ) => _binding.Verify(token, Issuer, Audience, _signingKey);

        internal Exception? Reject(
            string token
        ) => Record.Exception(() => Verify(token));
    }
}
