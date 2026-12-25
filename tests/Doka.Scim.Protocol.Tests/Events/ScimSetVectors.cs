using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

/// <summary>
/// Security event tokens that the Python library jwcrypto signed and encrypted, with the keys made for them alone.
/// </summary>
internal sealed class ScimSetVectors : IDisposable
{
    internal const string Issuer = "https://issuer.example";
    internal const string Audience = "https://receiver.example";

    private readonly ECDsa _recipientEc;
    private readonly RSA _recipientRsa;
    private readonly ECDsa _signer;
    private readonly JsonDocument _vectors;

    internal ScimSetVectors()
    {
        using var stream = typeof(ScimSetVectors).Assembly.GetManifestResourceStream("Scim.SetVectors")
            ?? throw new InvalidOperationException("The vectors are not embedded.");

        _vectors = JsonDocument.Parse(stream);
        var root = _vectors.RootElement;
        _signer = ECDsa.Create(Curve(root.GetProperty("signer")));
        _recipientEc = ECDsa.Create(Curve(root.GetProperty("ec")));
        _recipientRsa = RSA.Create(Rsa(root.GetProperty("rsa")));
        SigningKey = new ECDsaSecurityKey(_signer);
    }

    internal ECDsaSecurityKey SigningKey { get; }

    /// <summary>Gets the signed token that every encrypted vector contains.</summary>
    internal string Signed => Text(_vectors.RootElement, "signed");

    public void Dispose()
    {
        _signer.Dispose();
        _recipientEc.Dispose();
        _recipientRsa.Dispose();
        _vectors.Dispose();
    }

    /// <summary>Returns the vector of the given name.</summary>
    internal string Encrypted(
        string name
    ) => Text(_vectors.RootElement.GetProperty("encrypted"), name);

    /// <summary>Binds the recipient key of the vectors to a profile of the product.</summary>
    internal ScimSetEncryption Bind(
        ScimSetEncryptionProfile profile
    ) => new(
        profile == ScimSetEncryptionProfile.EcdhGcm
            ? new ECDsaSecurityKey(_recipientEc)
            : new RsaSecurityKey(_recipientRsa),
        profile);

    /// <summary>
    /// Decrypts a compact JWE with the primitives of RFC 7516 and RFC 7518 alone, without any code of the product.
    /// </summary>
    internal string Decrypt(
        string token
    )
    {
        var parts = token.Split('.');
        using var header = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(parts[0]));
        var wrapped = Base64UrlEncoder.DecodeBytes(parts[1]);
        var key = Text(header.RootElement, "alg") == "RSA-OAEP-256"
            ? _recipientRsa.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256)
            : UnwrapKey(DeriveKey(header.RootElement), wrapped);

        var iv = Base64UrlEncoder.DecodeBytes(parts[2]);
        var cipher = Base64UrlEncoder.DecodeBytes(parts[3]);
        var tag = Base64UrlEncoder.DecodeBytes(parts[4]);
        var additional = Encoding.ASCII.GetBytes(parts[0]);
        var content = Text(header.RootElement, "enc") == "A256GCM"
            ? OpenGcm(key, iv, cipher, tag, additional)
            : OpenCbc(key, iv, cipher, tag, additional);

        return Encoding.ASCII.GetString(content);
    }

    /// <summary>Derives the wrapping key of ECDH-ES+A256KW with the Concat KDF of RFC 7518 section 4.6.2.</summary>
    private byte[] DeriveKey(
        JsonElement header
    )
    {
        var algorithm = "ECDH-ES+A256KW"u8;
        var publicKey = header.GetProperty("epk");
        using var sender = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = Point(publicKey),
            });

        using var recipient = ECDiffieHellman.Create(_recipientEc.ExportParameters(true));
        byte[] info =
        [
            .. Length(algorithm.Length), .. algorithm, .. Party(header, "apu"), .. Party(header, "apv"),
            .. Length(256),
        ];

        return recipient.DeriveKeyFromHash(sender.PublicKey, HashAlgorithmName.SHA256, Length(1), info);
    }

    private static byte[] Party(
        JsonElement header,
        string name
    )
    {
        var value = header.TryGetProperty(name, out var encoded)
            ? Base64UrlEncoder.DecodeBytes(encoded.GetString())
            : [];

        return [.. Length(value.Length), .. value];
    }

    private static byte[] Length(
        int value
    ) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    /// <summary>Unwraps a key with the AES key wrap of RFC 3394.</summary>
    private static byte[] UnwrapKey(
        byte[] wrappingKey,
        byte[] wrapped
    )
    {
        using var aes = Aes.Create();
        aes.Key = wrappingKey;
        var blocks = wrapped.Length / 8 - 1;
        var register = wrapped[..8];
        var key = wrapped[8..];
        for (var step = 6 * blocks; step > 0; step--)
        {
            var offset = (step - 1) % blocks * 8;
            for (var index = 0; index < 4; index++)
            {
                register[7 - index] ^= (byte)(step >> (8 * index));
            }

            byte[] input = [.. register, .. key[offset..(offset + 8)]];
            var block = aes.DecryptEcb(input, PaddingMode.None);
            register = block[..8];
            block[8..]
                .CopyTo(key, offset);
        }

        return register.All(value => value == 0xA6)
            ? key
            : throw new CryptographicException("The wrapped key failed its integrity check.");
    }

    private static byte[] OpenGcm(
        byte[] key,
        byte[] iv,
        byte[] cipher,
        byte[] tag,
        byte[] additional
    )
    {
        using var gcm = new AesGcm(key, tag.Length);
        var content = new byte[cipher.Length];
        gcm.Decrypt(iv, cipher, tag, content, additional);

        return content;
    }

    /// <summary>Checks and opens A256CBC-HS512 as RFC 7518 section 5.2.2 describes it.</summary>
    private static byte[] OpenCbc(
        byte[] key,
        byte[] iv,
        byte[] cipher,
        byte[] tag,
        byte[] additional
    )
    {
        byte[] bits = [.. Length(0), .. Length(additional.Length * 8)];
        byte[] authenticated = [.. additional, .. iv, .. cipher, .. bits];
        var computed = HMACSHA512.HashData(key[..32], authenticated);
        if (!CryptographicOperations.FixedTimeEquals(computed.AsSpan(0, 32), tag))
        {
            throw new CryptographicException("The authentication tag does not match.");
        }

        using var aes = Aes.Create();
        aes.Key = key[32..];

        return aes.DecryptCbc(cipher, iv);
    }

    private static ECParameters Curve(
        JsonElement key
    ) => new()
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = Point(key),
        D = Bytes(key, "d"),
    };

    private static ECPoint Point(
        JsonElement key
    ) => new()
    {
        X = Bytes(key, "x"),
        Y = Bytes(key, "y"),
    };

    private static RSAParameters Rsa(
        JsonElement key
    ) => new()
    {
        Modulus = Bytes(key, "n"),
        Exponent = Bytes(key, "e"),
        D = Bytes(key, "d"),
        P = Bytes(key, "p"),
        Q = Bytes(key, "q"),
        DP = Bytes(key, "dp"),
        DQ = Bytes(key, "dq"),
        InverseQ = Bytes(key, "qi"),
    };

    private static byte[] Bytes(
        JsonElement key,
        string name
    ) => Base64UrlEncoder.DecodeBytes(Text(key, name));

    private static string Text(
        JsonElement element,
        string name
    ) => element
            .GetProperty(name)
            .GetString()
        ?? throw new InvalidOperationException("The vector has no " + name + ".");
}
