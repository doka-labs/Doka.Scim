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
            if (alg == ScimJoseValues.RsaOaep256)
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
            else if (alg == SecurityAlgorithms.EcdhEsA256kw
                && recipient is ECDsaSecurityKey ec)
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

                var kek = Derive(ephKey, ec, header);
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
                throw new NotSupportedException("Unagreed key management.");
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

    internal static string Decrypt(
        string token,
        SecurityKey recipient,
        string alg
    )
    {
        var parts = token.Split('.');
        if (parts.Length != 5)
        {
            throw new InvalidOperationException("Not a compact JWE.");
        }

        using var document = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(parts[0]));
        var h = document.RootElement;
        if (h
                .GetProperty(JwtHeaderParameterNames.Alg)
                .GetString()
            != alg
            || h
                .GetProperty(JwtHeaderParameterNames.Enc)
                .GetString()
            != SecurityAlgorithms.Aes256Gcm
            || h.TryGetProperty(JwtHeaderParameterNames.Zip, out _)
            || h.TryGetProperty(ScimJoseHeaderParameters.Critical, out _))
        {
            throw new InvalidOperationException("Unagreed encryption profile.");
        }

        var wrapped = Base64UrlEncoder.DecodeBytes(parts[1]);
        byte[] cek;
        if (alg == ScimJoseValues.RsaOaep256)
        {
            cek = UnwrapWithRecipient(recipient, alg, wrapped);
        }
        else if (alg == SecurityAlgorithms.EcdhEsA256kw
            && recipient is ECDsaSecurityKey ec)
        {
            cek = UnwrapWithAgreement(ec, h, wrapped);
        }
        else
        {
            throw new NotSupportedException("Unagreed key management.");
        }

        try
        {
            return DecryptContent(parts, cek);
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
        JsonElement h,
        byte[] wrapped
    )
    {
        using var publicEphemeral = EphemeralKey(h.GetProperty(JwtHeaderParameterNames.Epk));
        var headers = JsonSerializer.Deserialize<Dictionary<string, object>>(h.GetRawText())
            ?? throw new InvalidOperationException("Unagreed encryption profile.");

        var kek = Derive(ec, new ECDsaSecurityKey(publicEphemeral), headers);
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
        string[] parts,
        byte[] cek
    )
    {
        var iv = Base64UrlEncoder.DecodeBytes(parts[2]);
        var ciphertext = Base64UrlEncoder.DecodeBytes(parts[3]);
        var tag = Base64UrlEncoder.DecodeBytes(parts[4]);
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
            gcm.Decrypt(iv, ciphertext, tag, bytes, Encoding.ASCII.GetBytes(parts[0]));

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
        Dictionary<string, object> header
    )
    {
        var apu = header.TryGetValue(JwtHeaderParameterNames.Apu, out var u)
            ? u.ToString()
            : null;

        var apv = header.TryGetValue(JwtHeaderParameterNames.Apv, out var v)
            ? v.ToString()
            : null;

        return ((SymmetricSecurityKey)new EcdhKeyExchangeProvider(
            privateKey,
            publicKey,
            SecurityAlgorithms.EcdhEsA256kw,
            SecurityAlgorithms.Aes256Gcm).GenerateKdf(apu, apv)).Key;
    }
}
