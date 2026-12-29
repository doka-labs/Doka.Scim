namespace Doka.Scim.Protocol.Async;

internal static class ScimSetGcm
{
    internal static string Encrypt(
        string plaintext,
        SecurityKey recipient,
        string alg,
        IDictionary<string, object> extraHeaders
    )
    {
        var header = new Dictionary<string, object>(extraHeaders)
        {
            [JwtHeaderParameterNames.Alg] = alg,
            [JwtHeaderParameterNames.Enc] = SecurityAlgorithms.Aes256Gcm,
        };

        var cek = RandomNumberGenerator.GetBytes(32);
        try
        {
            byte[] wrapped;
            if (recipient is ECDsaSecurityKey ec)
            {
                using var ephemeral = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var ephKey = new ECDsaSecurityKey(ephemeral);
                var point = ephemeral.ExportParameters(false)
                    .Q;

                header[JwtHeaderParameterNames.Epk] = new
                {
                    kty = JsonWebAlgorithmsKeyTypes.EllipticCurve,
                    crv = JsonWebKeyECTypes.P256,
                    x = Base64UrlEncoder.Encode(point.X ?? throw NoPublicPoint()),
                    y = Base64UrlEncoder.Encode(point.Y ?? throw NoPublicPoint()),
                };

                var kek = Derive(ephKey, ec, apu: null, apv: null);
                try
                {
                    var key = new SymmetricSecurityKey(kek);
                    var wrap = key.CryptoProviderFactory.CreateKeyWrapProvider(key, SecurityAlgorithms.Aes256KW);
                    try
                    {
                        wrapped = wrap.WrapKey(cek);
                    }
                    finally
                    {
                        key.CryptoProviderFactory.ReleaseKeyWrapProvider(wrap);
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(kek);
                }
            }
            else
            {
                var wrap = recipient.CryptoProviderFactory.CreateKeyWrapProvider(recipient, alg);
                try
                {
                    wrapped = wrap.WrapKey(cek);
                }
                finally
                {
                    recipient.CryptoProviderFactory.ReleaseKeyWrapProvider(wrap);
                }
            }

            var protectedHeader = Base64UrlEncoder.Encode(JsonSerializer.Serialize(header));
            var iv = RandomNumberGenerator.GetBytes(12);
            var bytes = Encoding.UTF8.GetBytes(plaintext);
            var ciphertext = new byte[bytes.Length];
            var tag = new byte[16];
            try
            {
                using var gcm = new AesGcm(cek, 16);
                gcm.Encrypt(iv, bytes, ciphertext, tag, Encoding.ASCII.GetBytes(protectedHeader));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }

            return string.Join(
                '.',
                protectedHeader,
                Base64UrlEncoder.Encode(wrapped),
                Base64UrlEncoder.Encode(iv),
                Base64UrlEncoder.Encode(ciphertext),
                Base64UrlEncoder.Encode(tag));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cek);
        }
    }

    /// <summary>
    ///     Decrypts the five segments of a token whose protected header the caller has checked against the agreed
    ///     profile.
    /// </summary>
    internal static string Decrypt(
        string[] segments,
        JsonElement header,
        SecurityKey recipient,
        string alg
    )
    {
        var wrapped = Base64UrlEncoder.DecodeBytes(segments[1]);
        var cek = recipient is ECDsaSecurityKey ec
            ? UnwrapWithAgreement(ec, header, wrapped)
            : UnwrapWithRecipient(recipient, alg, wrapped);

        try
        {
            return DecryptContent(segments, cek);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cek);
        }
    }

    private static byte[] UnwrapWithRecipient(
        SecurityKey recipient,
        string alg,
        byte[] wrapped
    )
    {
        var wrap = recipient.CryptoProviderFactory.CreateKeyWrapProviderForUnwrap(recipient, alg);
        try
        {
            return wrap.UnwrapKey(wrapped);
        }
        finally
        {
            recipient.CryptoProviderFactory.ReleaseKeyWrapProvider(wrap);
        }
    }

    private static byte[] UnwrapWithAgreement(
        ECDsaSecurityKey ec,
        JsonElement header,
        byte[] wrapped
    )
    {
        using var publicEphemeral = EphemeralKey(header.GetProperty(JwtHeaderParameterNames.Epk));
        var kek = Derive(
            ec,
            new ECDsaSecurityKey(publicEphemeral),
            PartyInformation(header, JwtHeaderParameterNames.Apu),
            PartyInformation(header, JwtHeaderParameterNames.Apv));

        try
        {
            var key = new SymmetricSecurityKey(kek);
            var wrap = key.CryptoProviderFactory.CreateKeyWrapProviderForUnwrap(key, SecurityAlgorithms.Aes256KW);
            try
            {
                return wrap.UnwrapKey(wrapped);
            }
            finally
            {
                key.CryptoProviderFactory.ReleaseKeyWrapProvider(wrap);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>Reads optional party information, which a header carries as text or not at all.</summary>
    /// <remarks>https://www.rfc-editor.org/rfc/rfc7518#section-4.6.1.2</remarks>
    private static string? PartyInformation(
        JsonElement header,
        string name
    ) => header.TryGetProperty(name, out var value)
        ? value.GetString() ?? throw new InvalidOperationException("Invalid party information.")
        : null;

    private static string Coordinate(
        JsonElement epk,
        string name
    ) => epk
            .GetProperty(name)
            .GetString()
        ?? throw new InvalidOperationException("Unagreed epk.");

    private static CryptographicException NoPublicPoint() => new("The ephemeral key exported no public point.");

    private static ECDsa EphemeralKey(
        JsonElement epk
    )
    {
        if (epk
                .GetProperty(JsonWebKeyParameterNames.Kty)
                .GetString()
            != JsonWebAlgorithmsKeyTypes.EllipticCurve
            || epk
                .GetProperty(JsonWebKeyParameterNames.Crv)
                .GetString()
            != JsonWebKeyECTypes.P256
            || epk.TryGetProperty(JsonWebKeyParameterNames.D, out _))
        {
            throw new InvalidOperationException("Unagreed epk.");
        }

        var x = Base64UrlEncoder.DecodeBytes(Coordinate(epk, JsonWebKeyParameterNames.X));
        var y = Base64UrlEncoder.DecodeBytes(Coordinate(epk, JsonWebKeyParameterNames.Y));

        if (x.Length != 32
            || y.Length != 32)
        {
            throw new InvalidOperationException("Invalid P-256 public key.");
        }

        return ECDsa.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint
                {
                    X = x,
                    Y = y,
                },
            });
    }

    private static string DecryptContent(
        string[] segments,
        byte[] cek
    )
    {
        var iv = Base64UrlEncoder.DecodeBytes(segments[2]);
        var ciphertext = Base64UrlEncoder.DecodeBytes(segments[3]);
        var tag = Base64UrlEncoder.DecodeBytes(segments[4]);
        if (cek.Length != 32
            || iv.Length != 12
            || tag.Length != 16)
        {
            throw new InvalidOperationException("Unagreed GCM sizes.");
        }

        var bytes = new byte[ciphertext.Length];
        try
        {
            using var gcm = new AesGcm(cek, 16);
            gcm.Decrypt(iv, ciphertext, tag, bytes, Encoding.ASCII.GetBytes(segments[0]));

            return new UTF8Encoding(false, true).GetString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static byte[] Derive(
        ECDsaSecurityKey privateKey,
        ECDsaSecurityKey publicKey,
        string? apu,
        string? apv
    ) => ((SymmetricSecurityKey)new EcdhKeyExchangeProvider(
        privateKey,
        publicKey,
        SecurityAlgorithms.EcdhEsA256kw,
        SecurityAlgorithms.Aes256Gcm).GenerateKdf(apu, apv)).Key;
}
