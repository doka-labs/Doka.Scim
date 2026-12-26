using System.Security.Cryptography;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimSetEncryptionInteroperabilityTests
{
    private static readonly DateTimeOffset s_issued = DateTimeOffset.FromUnixTimeSeconds(1458496404);

    public static TheoryData<ScimSetEncryptionProfile, string, string> Profiles => new()
    {
        { ScimSetEncryptionProfile.RsaCbc, "RSA-OAEP-256", "A256CBC-HS512" },
        { ScimSetEncryptionProfile.RsaGcm, "RSA-OAEP-256", "A256GCM" },
        { ScimSetEncryptionProfile.EcdhGcm, "ECDH-ES+A256KW", "A256GCM" },
    };

    // WHY: Both vectors anchor the counterpart to the standards, so that it cannot repeat an error of the product.
    // https://www.rfc-editor.org/rfc/rfc7518#appendix-C
    [Fact]
    public void DeriveKey_VectorOfRfc7518_ReturnsThePublishedKey()
    {
        // Arrange
        byte[] secret =
        [
            158, 86, 217, 29, 129, 113, 53, 211, 114, 131, 66, 131, 191, 132, 38, 156, 251, 49, 110, 163, 218, 128,
            106, 72, 246, 218, 167, 121, 140, 254, 144, 196,
        ];

        // Act
        var key = ScimIndependentJwe.DeriveKey(secret, "A128GCM", "Alice"u8.ToArray(), "Bob"u8.ToArray(), 128);

        // Assert
        Assert.Equal("VqqN6vgjbSBcIijNcacQGg", Base64UrlEncoder.Encode(key));
    }

    // https://www.rfc-editor.org/rfc/rfc3394#section-4.6
    [Fact]
    public void WrapKey_VectorOfRfc3394_ReturnsThePublishedCiphertext()
    {
        // Arrange
        var wrapping = Convert.FromHexString("000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F");
        var key = Convert.FromHexString("00112233445566778899AABBCCDDEEFF000102030405060708090A0B0C0D0E0F");

        // Act
        var wrapped = ScimIndependentJwe.WrapKey(wrapping, key);

        // Assert
        Assert.Equal(
            "28C9F404C4B810F4CBCCB35CFB87F8263F5786E2D80ED326CBC7F0E71A99F43BFB988B9B7A02DD21",
            Convert.ToHexString(wrapped));
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void VerifyAsync_TokenOfTheIndependentImplementation_ReturnsTheClaims(
        ScimSetEncryptionProfile profile,
        string algorithm,
        string encryption
    )
    {
        // Arrange
        using var parties = new Parties(profile);
        var token = ScimIndependentJwe.Encrypt(parties.Signed, parties.Recipient, algorithm, encryption);

        // Act
        var claims = parties.Binding.Verify(token, "issuer", "receiver", parties.SigningKey);

        // Assert
        Assert.Equal(
            "transaction",
            claims
                .GetProperty("txn")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Encrypt_SignedSet_IsReadByTheIndependentImplementation(
        ScimSetEncryptionProfile profile,
        string algorithm,
        string encryption
    )
    {
        // Arrange
        using var parties = new Parties(profile);

        // Act
        var token = parties.Binding.Encrypt(parties.Signed);

        // Assert
        Assert.Equal(parties.Signed, ScimIndependentJwe.Decrypt(token, parties.Recipient, algorithm, encryption));
    }

    // WHY: Each token is a valid JWE for the key of the recipient; only its profile differs from the agreed one. A
    // recipient that followed the header would let the sender choose the protection.
    [Theory]
    [InlineData(ScimSetEncryptionProfile.RsaCbc, "RSA-OAEP-256", "A256GCM")]
    [InlineData(ScimSetEncryptionProfile.RsaGcm, "RSA-OAEP-256", "A256CBC-HS512")]
    [InlineData(ScimSetEncryptionProfile.EcdhGcm, "ECDH-ES+A256KW", "A256CBC-HS512")]
    [InlineData(ScimSetEncryptionProfile.RsaGcm, "RSA-OAEP", "A256GCM")]
    public void VerifyAsync_AnotherAlgorithmThanAgreed_RejectsWithBadRequest(
        ScimSetEncryptionProfile profile,
        string algorithm,
        string encryption
    )
    {
        // Arrange
        using var parties = new Parties(profile);
        var token = ScimIndependentJwe.Encrypt(parties.Signed, parties.Recipient, algorithm, encryption);
        var (binding, key) = (parties.Binding, parties.SigningKey);

        // Act
        var error = Record.Exception(() => binding
            .Verify(token, "issuer", "receiver", key)
            .ToString());

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("Invalid protected security event token.", rejection.Message);
    }

    /// <summary>A publisher with a signed SET and a recipient with the encryption key of one profile.</summary>
    private sealed class Parties : IDisposable
    {
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        internal Parties(
            ScimSetEncryptionProfile profile
        )
        {
            if (profile == ScimSetEncryptionProfile.EcdhGcm)
            {
                var recipient = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                Recipient = recipient;
                Binding = new ScimSetEncryption(new ECDsaSecurityKey(recipient), profile);
            }
            else
            {
                var recipient = RSA.Create(2048);
                Recipient = recipient;
                Binding = new ScimSetEncryption(new RsaSecurityKey(recipient), profile);
            }

            SigningKey = new ECDsaSecurityKey(_signer);
            Signed = ScimSetCodec.Sign(
                "issuer",
                "receiver",
                "transaction",
                "/Users/1",
                ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
                s_issued,
                new SigningCredentials(SigningKey, SecurityAlgorithms.EcdsaSha256));
        }

        internal AsymmetricAlgorithm Recipient { get; }

        internal ScimSetEncryption Binding { get; }

        internal ECDsaSecurityKey SigningKey { get; }

        internal string Signed { get; }

        public void Dispose()
        {
            Recipient.Dispose();
            _signer.Dispose();
        }
    }
}
