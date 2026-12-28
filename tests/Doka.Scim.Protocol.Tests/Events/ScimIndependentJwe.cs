using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Doka.Scim.Protocol.Tests.Events;

/// <summary>
///     A second implementation of the compact JWE profiles, written from RFC 7516 and RFC 7518 on the platform
///     primitives. It shares no code with the product or its token library.
/// </summary>
internal static class ScimIndependentJwe
{
    private const string KeyAgreement = "ECDH-ES+A256KW";

    /// <summary>
    ///     Encrypts a text for the recipient under the given algorithms. A test changes the header before it is
    ///     authenticated, or takes a content key of another length, so that the token fails for no other reason.
    /// </summary>
    internal static string Encrypt(
        string text,
        AsymmetricAlgorithm recipient,
        string algorithm,
        string encryption,
        Action<JsonObject>? changeHeader = null,
        int? contentKeyBytes = null
    )
    {
        var header = new JsonObject
        {
            ["alg"] = algorithm,
            ["enc"] = encryption,
            ["cty"] = "JWT",
            ["typ"] = "secevent+jwt",
        };

        var contentKey = RandomNumberGenerator.GetBytes(
            contentKeyBytes
            ?? (encryption == "A256CBC-HS512"
                ? 64
                : 32));

        byte[] encryptedKey;
        if (recipient is RSA rsa)
        {
            changeHeader?.Invoke(header);
            encryptedKey = rsa.Encrypt(
                contentKey,
                algorithm == "RSA-OAEP"
                    ? RSAEncryptionPadding.OaepSHA1
                    : RSAEncryptionPadding.OaepSHA256);
        }
        else
        {
            using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var point = ephemeral.ExportParameters(false)
                .Q;

            header["epk"] = new JsonObject
            {
                ["kty"] = "EC",
                ["crv"] = "P-256",
                ["x"] = Encode(point.X ?? []),
                ["y"] = Encode(point.Y ?? []),
            };

            using var agreed = Agreement((ECDsa)recipient);
            var secret = ephemeral.DeriveRawSecretAgreement(agreed.PublicKey);
            changeHeader?.Invoke(header);
            encryptedKey = WrapKey(
                DeriveKey(secret, KeyAgreement, PartyOrNone(header, "apu"), PartyOrNone(header, "apv")),
                contentKey);
        }

        var protectedHeader = Encode(Encoding.UTF8.GetBytes(header.ToJsonString()));
        var (vector, cipher, tag) = encryption == "A256CBC-HS512"
            ? EncryptCbc(contentKey, Encoding.UTF8.GetBytes(text), Encoding.ASCII.GetBytes(protectedHeader))
            : EncryptGcm(contentKey, Encoding.UTF8.GetBytes(text), Encoding.ASCII.GetBytes(protectedHeader));

        return string.Join('.', protectedHeader, Encode(encryptedKey), Encode(vector), Encode(cipher), Encode(tag));
    }

    /// <summary>Decrypts a compact JWE of the given algorithms with the private key of the recipient.</summary>
    internal static string Decrypt(
        string token,
        AsymmetricAlgorithm recipient,
        string algorithm,
        string encryption
    )
    {
        var parts = token.Split('.');
        using var document = JsonDocument.Parse(Decode(parts[0]));
        var header = document.RootElement;
        Assert.Equal(algorithm, Text(header, "alg"));
        Assert.Equal(encryption, Text(header, "enc"));
        var encryptedKey = Decode(parts[1]);
        byte[] contentKey;
        if (recipient is RSA rsa)
        {
            contentKey = rsa.Decrypt(encryptedKey, RSAEncryptionPadding.OaepSHA256);
        }
        else
        {
            var point = header.GetProperty("epk");
            using var sender = ECDiffieHellman.Create(
                new ECParameters
                {
                    Curve = ECCurve.NamedCurves.nistP256,
                    Q = new ECPoint
                    {
                        X = Decode(Text(point, "x")),
                        Y = Decode(Text(point, "y")),
                    },
                });

            using var own = Agreement((ECDsa)recipient);
            var secret = own.DeriveRawSecretAgreement(sender.PublicKey);
            contentKey = UnwrapKey(
                DeriveKey(secret, KeyAgreement, Party(header, "apu"), Party(header, "apv")),
                encryptedKey);
        }

        var associated = Encoding.ASCII.GetBytes(parts[0]);

        return Encoding.UTF8.GetString(
            encryption == "A256CBC-HS512"
                ? DecryptCbc(contentKey, Decode(parts[2]), Decode(parts[3]), Decode(parts[4]), associated)
                : DecryptGcm(contentKey, Decode(parts[2]), Decode(parts[3]), Decode(parts[4]), associated));
    }

    /// <summary>Derives a 256-bit key with the Concat KDF.</summary>
    /// <remarks>https://www.rfc-editor.org/rfc/rfc7518#section-4.6.2</remarks>
    internal static byte[] DeriveKey(
        byte[] secret,
        string algorithm,
        byte[] producer,
        byte[] consumer,
        int bits = 256
    )
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData([0, 0, 0, 1]);
        hash.AppendData(secret);
        foreach (var field in new[] { Encoding.ASCII.GetBytes(algorithm), producer, consumer })
        {
            hash.AppendData(BigEndian(field.Length));
            hash.AppendData(field);
        }

        hash.AppendData(BigEndian(bits));

        return hash
            .GetHashAndReset()
            .AsSpan(0, bits / 8)
            .ToArray();
    }

    /// <summary>Wraps a key with the AES Key Wrap algorithm.</summary>
    /// <remarks>https://www.rfc-editor.org/rfc/rfc3394#section-2.2.1</remarks>
    internal static byte[] WrapKey(
        byte[] wrappingKey,
        byte[] key
    )
    {
        using var aes = Aes.Create();
        aes.Key = wrappingKey;
        var blocks = key.Length / 8;
        var result = new byte[key.Length + 8];
        result
            .AsSpan(0, 8)
            .Fill(0xA6);

        key.CopyTo(result, 8);
        var block = new byte[16];
        for (var step = 1L; step <= 6L * blocks; step++)
        {
            var row = (int)((step - 1) % blocks) + 1;
            result
                .AsSpan(0, 8)
                .CopyTo(block);

            result
                .AsSpan(row * 8, 8)
                .CopyTo(block.AsSpan(8));

            var output = aes.EncryptEcb(block, PaddingMode.None);
            BinaryPrimitives.WriteInt64BigEndian(result, BinaryPrimitives.ReadInt64BigEndian(output) ^ step);
            output
                .AsSpan(8)
                .CopyTo(result.AsSpan(row * 8));
        }

        return result;
    }

    private static byte[] UnwrapKey(
        byte[] wrappingKey,
        byte[] wrapped
    )
    {
        using var aes = Aes.Create();
        aes.Key = wrappingKey;
        var blocks = wrapped.Length / 8 - 1;
        var result = wrapped.ToArray();
        var block = new byte[16];
        for (var step = 6L * blocks; step > 0; step--)
        {
            var row = (int)((step - 1) % blocks) + 1;
            BinaryPrimitives.WriteInt64BigEndian(block, BinaryPrimitives.ReadInt64BigEndian(result) ^ step);
            result
                .AsSpan(row * 8, 8)
                .CopyTo(block.AsSpan(8));

            var output = aes.DecryptEcb(block, PaddingMode.None);
            output
                .AsSpan(0, 8)
                .CopyTo(result);

            output
                .AsSpan(8)
                .CopyTo(result.AsSpan(row * 8));
        }

        Assert.All(result[..8], value => Assert.Equal(0xA6, value));

        return result[8..];
    }

    private static (byte[] Vector, byte[] Cipher, byte[] Tag) EncryptCbc(
        byte[] key,
        byte[] text,
        byte[] associated
    )
    {
        using var aes = Aes.Create();
        aes.Key = key[32..];
        var vector = RandomNumberGenerator.GetBytes(16);
        var cipher = aes.EncryptCbc(text, vector);

        return (vector, cipher, Authenticate(key, vector, cipher, associated));
    }

    private static byte[] DecryptCbc(
        byte[] key,
        byte[] vector,
        byte[] cipher,
        byte[] tag,
        byte[] associated
    )
    {
        Assert.Equal(Authenticate(key, vector, cipher, associated), tag);
        using var aes = Aes.Create();
        aes.Key = key[32..];

        return aes.DecryptCbc(cipher, vector);
    }

    /// <summary>Computes the truncated HMAC of the CBC profile.</summary>
    /// <remarks>https://www.rfc-editor.org/rfc/rfc7518#section-5.2.2.1</remarks>
    private static byte[] Authenticate(
        byte[] key,
        byte[] vector,
        byte[] cipher,
        byte[] associated
    )
    {
        var length = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(length, associated.Length * 8L);
        byte[] content = [.. associated, .. vector, .. cipher, .. length];

        return HMACSHA512
            .HashData(key[..32], content)[..32];
    }

    private static (byte[] Vector, byte[] Cipher, byte[] Tag) EncryptGcm(
        byte[] key,
        byte[] text,
        byte[] associated
    )
    {
        using var aes = new AesGcm(key, 16);
        var vector = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[text.Length];
        var tag = new byte[16];
        aes.Encrypt(vector, text, cipher, tag, associated);

        return (vector, cipher, tag);
    }

    private static byte[] DecryptGcm(
        byte[] key,
        byte[] vector,
        byte[] cipher,
        byte[] tag,
        byte[] associated
    )
    {
        using var aes = new AesGcm(key, 16);
        var text = new byte[cipher.Length];
        aes.Decrypt(vector, cipher, tag, text, associated);

        return text;
    }

    private static ECDiffieHellman Agreement(
        ECDsa key
    ) => ECDiffieHellman.Create(key.ExportParameters(true));

    private static byte[] Party(
        JsonElement header,
        string name
    ) => header.TryGetProperty(name, out var value)
        ? Decode(value.GetString() ?? string.Empty)
        : [];

    /// <summary>Reads the party information a header carries as text; any other value counts as absent.</summary>
    private static byte[] PartyOrNone(
        JsonObject header,
        string name
    ) => header[name] is JsonValue value && value.TryGetValue<string>(out var text)
        ? Decode(text)
        : [];

    private static byte[] BigEndian(
        int value
    )
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);

        return bytes;
    }

    private static string Text(
        JsonElement container,
        string name
    ) => container
            .GetProperty(name)
            .GetString()
        ?? string.Empty;

    private static string Encode(
        byte[] bytes
    ) => Base64Url.EncodeToString(bytes);

    private static byte[] Decode(
        string text
    ) => Base64Url.DecodeFromChars(text);
}
