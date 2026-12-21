namespace Doka.Scim.Protocol.Async;

/// <summary>
///     Encrypts a signed SET for one explicitly configured recipient and validates both nested protection layers.
/// </summary>
[PublicAPI]
public sealed class ScimSetEncryption
{
    private readonly string _alg;
    private readonly string _enc;
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };
    private readonly SecurityKey _recipient;

    /// <summary>Binds trusted recipient key material and an explicit agreed profile, borrowing the host key.</summary>
    public ScimSetEncryption(
        SecurityKey recipient,
        ScimSetEncryptionProfile profile = ScimSetEncryptionProfile.RsaCbc
    )
    {
        ArgumentNullException.ThrowIfNull(recipient);
        if (!Enum.IsDefined(profile))
        {
            throw new ArgumentOutOfRangeException(nameof(profile));
        }

        _enc = profile == ScimSetEncryptionProfile.RsaCbc
            ? SecurityAlgorithms.Aes256CbcHmacSha512
            : SecurityAlgorithms.Aes256Gcm;

        if (profile == ScimSetEncryptionProfile.EcdhGcm)
        {
            if (recipient is not ECDsaSecurityKey ec
                || ec.ECDsa.ExportParameters(false)
                    .Curve.Oid.Value
                != "1.2.840.10045.3.1.7")
            {
                throw new ArgumentException("Expected a P-256 recipient key.", nameof(recipient));
            }

            _alg = SecurityAlgorithms.EcdhEsA256kw;
            _recipient = new ECDsaSecurityKey(ec.ECDsa)
            {
                KeyId = ec.KeyId,
                CryptoProviderFactory = new CryptoProviderFactory(),
            };
        }
        else
        {
            if (recipient is not RsaSecurityKey { Rsa: not null } rsa
                || rsa.KeySize < 2048)
            {
                throw new ArgumentException("Expected an RSA recipient key of at least 2048 bits.", nameof(recipient));
            }

            _alg = ScimJoseValues.RsaOaep256;
            _recipient = new RsaSecurityKey(rsa.Rsa)
            {
                KeyId = rsa.KeyId,
                CryptoProviderFactory = new CryptoProviderFactory { CustomCryptoProvider = new ScimRsaOaep256() },
            };
        }
    }

    internal string RecipientBinding
        => _alg + "/" + _enc + "/" + Base64UrlEncoder.Encode(_recipient.ComputeJwkThumbprint());

    /// <summary>Encrypts the existing signed event without replacing its claims or transaction identity.</summary>
    public string Encrypt(
        string signedToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(signedToken);
        if (signedToken.Count(character => character == '.') != 2)
        {
            throw new ArgumentException("Expected an inner compact JWS.", nameof(signedToken));
        }

        if (_enc == SecurityAlgorithms.Aes256Gcm)
        {
            var headers = new Dictionary<string, object>
            {
                [JwtHeaderParameterNames.Cty] = JwtConstants.HeaderType,
                [JwtHeaderParameterNames.Typ] = ScimJoseValues.SecurityEventJwt,
            };

            if (_recipient.KeyId is not null)
            {
                headers[JwtHeaderParameterNames.Kid] = _recipient.KeyId;
            }

            return ScimSetGcm.Encrypt(signedToken, _recipient, _alg, headers);
        }

        var credentials = new EncryptingCredentials(_recipient, _alg, _enc)
        {
            KeyExchangePublicKey = _recipient,
            CryptoProviderFactory = _recipient.CryptoProviderFactory,
        };

        return _handler.EncryptToken(
            signedToken,
            credentials,
            new Dictionary<string, object>
            {
                [JwtHeaderParameterNames.Typ] = ScimJoseValues.SecurityEventJwt,
                [JwtHeaderParameterNames.Cty] = JwtConstants.HeaderType,
            });
    }

    /// <summary>
    ///     Authenticates and decrypts the configured JWE, then verifies the signed and typed SCIM event inside.
    /// </summary>
    public async Task<JsonElement> VerifyAsync(
        string token,
        string issuer,
        string audience,
        SecurityKey signingKey,
        string signingAlgorithm = SecurityAlgorithms.EcdsaSha256,
        int maxBytes = 10485760,
        ScimSetEventPolicy? eventPolicy = null
    )
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(audience);
        ArgumentNullException.ThrowIfNull(signingKey);
        ArgumentNullException.ThrowIfNull(signingAlgorithm);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        if (string.IsNullOrEmpty(token)
            || token.Length > maxBytes)
        {
            throw Invalid();
        }

        var segments = token.Split('.');
        if (segments.Length != 5
            || segments.Any(segment => segment.Length == 0))
        {
            throw Invalid();
        }

        try
        {
            using var document = ScimJsonInput.Read(Base64UrlEncoder.DecodeBytes(segments[0]), 64);
            var fields = document.RootElement;
            if (fields
                    .GetProperty(JwtHeaderParameterNames.Alg)
                    .GetString()
                != _alg
                || fields
                    .GetProperty(JwtHeaderParameterNames.Enc)
                    .GetString()
                != _enc
                || !ScimSetCodec.MediaType(
                    fields
                        .GetProperty(JwtHeaderParameterNames.Cty)
                        .GetString(),
                    JwtConstants.HeaderType)
                || fields.TryGetProperty(JwtHeaderParameterNames.Zip, out _)
                || fields.TryGetProperty(ScimJoseHeaderParameters.Critical, out _)
                || (fields.TryGetProperty(JwtHeaderParameterNames.Typ, out var typ)
                    && !ScimSetCodec.MediaType(typ.GetString(), ScimJoseValues.SecurityEventJwt))
                || (fields.TryGetProperty(JwtHeaderParameterNames.Kid, out var kid)
                    && _recipient.KeyId is not null
                    && kid.GetString() != _recipient.KeyId))
            {
                throw Invalid();
            }

            var inner = _enc == SecurityAlgorithms.Aes256Gcm
                ? ScimSetGcm.Decrypt(token, _recipient, _alg)
                : _handler.DecryptToken(
                    new JsonWebToken(token),
                    new TokenValidationParameters
                    {
                        TokenDecryptionKey = _recipient,
                        CryptoProviderFactory = _recipient.CryptoProviderFactory,
                    });

            return await ScimSetCodec
                .VerifyAsync(
                    inner,
                    issuer,
                    audience,
                    signingKey,
                    signingAlgorithm,
                    maxBytes,
                    eventPolicy)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException
                or KeyNotFoundException
                or FormatException
                or InvalidOperationException
                or ArgumentException
                or SecurityTokenException
                or CryptographicException
            || error is ScimProtocolException and not ScimSetValidationException)
        {
            throw Invalid();
        }
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        null,
        "Invalid protected security event token.");
}
