namespace Doka.Scim.Protocol.Async;

public static partial class ScimSetCodec
{
    private static JsonElement VerifyToken(
        string token,
        string issuer,
        string audience,
        SecurityKey verificationKey,
        string algorithm,
        int maxBytes,
        ScimSetEventPolicy policy
    )
    {
        if (string.IsNullOrEmpty(token)
            || token.Length > maxBytes
            || algorithm == SecurityAlgorithms.None)
        {
            throw Invalid();
        }

        var parts = token.Split('.');
        if (parts.Length != 3
            || parts.Any(part => part.Length == 0))
        {
            throw Invalid();
        }

        try
        {
            using var header = ScimJsonInput.Read(Base64UrlEncoder.DecodeBytes(parts[0]), 64);
            var jose = header.RootElement;
            ValidateHeader(jose, algorithm);

            using var claims = ScimJsonInput.Read(Base64UrlEncoder.DecodeBytes(parts[1]), 64);
            var root = claims.RootElement;
            var hasAudience = root.TryGetProperty(JwtRegisteredClaimNames.Aud, out _);
            if ((!hasAudience && !policy.SingleAudienceIssuer)
                || (policy.ForbidExpiration && root.TryGetProperty(JwtRegisteredClaimNames.Exp, out _)))
            {
                throw Invalid();
            }

            ValidateSignatureAndIdentity(
                parts,
                jose,
                root,
                issuer,
                audience,
                verificationKey,
                algorithm,
                hasAudience);

            ValidateTimes(root, policy);
            ValidateEnvelope(root, policy);

            return root.Clone();
        }
        catch (Exception error) when (error is JsonException
            or KeyNotFoundException
            or FormatException
            or InvalidOperationException
            or ArgumentException
            or ScimProtocolException and not ScimSetValidationException)
        {
            throw Invalid();
        }
    }

    private static void ValidateHeader(
        JsonElement jose,
        string algorithm
    )
    {
        if (jose
                .GetProperty(JwtHeaderParameterNames.Alg)
                .GetString()
            != algorithm
            || !MediaType(
                jose
                    .GetProperty(JwtHeaderParameterNames.Typ)
                    .GetString(),
                ScimJoseValues.SecurityEventJwt)
            || jose.TryGetProperty(ScimJoseHeaderParameters.Critical, out _)
            || jose.TryGetProperty(ScimJoseHeaderParameters.Base64UrlEncodePayload, out _))
        {
            throw Invalid();
        }
    }

    /// <summary>Checks the subject, event and transaction claims of a signed envelope.</summary>
    private static void ValidateEnvelope(
        JsonElement root,
        ScimSetEventPolicy policy
    )
    {
        var subject = root.GetProperty(ScimSetClaims.SubjectId);
        var events = root.GetProperty(ScimSetClaims.Events);
        if (root.TryGetProperty(JwtRegisteredClaimNames.Sub, out _)
            || string.IsNullOrEmpty(
                root
                    .GetProperty(JwtRegisteredClaimNames.Jti)
                    .GetString())
            || (root.TryGetProperty(ScimSetClaims.TransactionId, out var txn)
                ? string.IsNullOrEmpty(txn.GetString())
                : policy.RequiresTransaction || events.TryGetProperty(ScimEventUris.AsyncResponse, out _))
            || subject
                .GetProperty(ScimSubjectIdentifiers.Format)
                .GetString()
            != ScimSubjectIdentifiers.ScimFormat
            || !ValidSubject(
                subject
                    .GetProperty(ScimSubjectIdentifiers.Uri)
                    .GetString())
            || events.ValueKind != JsonValueKind.Object
            || HasForbiddenDeleteDescription(name => events.TryGetProperty(name, out _))
            || !events
                .EnumerateObject()
                .Any()
            || events
                .EnumerateObject()
                .Any(item => item.Value.ValueKind != JsonValueKind.Object
                    || !ScimReferenceUri.IsAbsoluteUri(item.Name)
                    || item.Value.TryGetProperty(ScimSetClaims.SubjectId, out _)))
        {
            throw Invalid();
        }

        foreach (var member in subject.EnumerateObject())
        {
            if (member.Name is not (ScimSubjectIdentifiers.Format or ScimSubjectIdentifiers.Uri)
                && !ValidIdentifier(member.Name, member.Value, policy))
            {
                throw Invalid();
            }
        }

        policy.Validate(
            events,
            subject.TryGetProperty(ScimAttributeNames.Id, out var subjectId)
                ? subjectId.GetString()
                : null);
    }

    private static bool HasForbiddenDeleteDescription(
        Func<string, bool> contains
    )
    {
        return contains(ScimEventUris.Delete + ":notice")
            || contains(ScimEventUris.Delete + ":full")
            || (contains(ScimEventUris.Delete) && contains(ScimEventUris.FeedRemove));
    }

    private static bool ValidIdentifier(
        string name,
        JsonElement value,
        ScimSetEventPolicy policy
    ) => name switch
    {
        ScimAttributeNames.Id => value.ValueKind == JsonValueKind.String
            && ScimResourceIdentifier.IsResourceId(value.GetString()),
        ScimAttributeNames.ExternalId => value.ValueKind == JsonValueKind.String && !value.ValueEquals(""),
        _ => policy.AllowsSubjectIdentifier?.Invoke(name, value) == true,
    };

    private static void ValidateSignatureAndIdentity(
        string[] parts,
        JsonElement jose,
        JsonElement claims,
        string issuer,
        string audience,
        SecurityKey key,
        string algorithm,
        bool hasAudience
    )
    {
        var parameters = new TokenValidationParameters
        {
            ValidIssuer = issuer,
            ValidAudience = audience,
            ValidateAudience = hasAudience,
            IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = key,
            ValidAlgorithms = [algorithm],
        };

        // WHY: IdentityModel's registered time-claim reader coerces to Int64. Supply only the verified policy metadata
        // to its validators.
        var metadata = new JsonWebToken(jose.GetRawText(), "{}") { SigningKey = key };
        try
        {
            Validators.ValidateAlgorithm(algorithm, key, metadata, parameters);
            var factory = key.CryptoProviderFactory;

            // WHY: The host owns the key and may dispose it. A cached provider would keep the disposed key and serve it
            // to the same key loaded again, which then rejects valid tokens.
            var verifier = factory.CreateForVerifying(key, algorithm, false);
            try
            {
                if (!verifier.Verify(
                    Encoding.ASCII.GetBytes(string.Concat(parts[0], ".", parts[1])),
                    Base64UrlEncoder.DecodeBytes(parts[2])))
                {
                    throw new ScimSetValidationException(ScimSetErrorCodes.InvalidKey);
                }
            }
            finally
            {
                factory.ReleaseSignatureProvider(verifier);
            }

            Validators.ValidateIssuerSecurityKey(key, metadata, parameters);
            Validators.ValidateIssuer(
                claims
                    .GetProperty(JwtRegisteredClaimNames.Iss)
                    .GetString(),
                metadata,
                parameters);

            if (hasAudience)
            {
                var value = claims.GetProperty(JwtRegisteredClaimNames.Aud);

                // WHY: The validator skips a null audience; dropping it here keeps that answer without a null entry.
                var audiences = value.ValueKind == JsonValueKind.Array
                    ? value
                        .EnumerateArray()
                        .Select(item => item.GetString())
                        .OfType<string>()
                        .ToArray()
                    : value.GetString() is { } single
                        ? [single]
                        : [];

                Validators.ValidateAudience(audiences, metadata, parameters);
            }
        }
        catch (SecurityTokenInvalidAudienceException)
        {
            throw new ScimSetValidationException(ScimSetErrorCodes.InvalidAudience);
        }
        catch (SecurityTokenInvalidIssuerException)
        {
            throw new ScimSetValidationException(ScimSetErrorCodes.InvalidIssuer);
        }
        catch (Exception error) when (
            error is SecurityTokenException or CryptographicException or NotSupportedException)
        {
            throw new ScimSetValidationException(ScimSetErrorCodes.InvalidKey);
        }
    }

    private static void ValidateTimes(
        JsonElement root,
        ScimSetEventPolicy policy
    )
    {
        ScimNumericDate.RequireNumber(root.GetProperty(JwtRegisteredClaimNames.Iat));
        if (root.TryGetProperty(ScimSetClaims.TimeOfEvent, out var occurred))
        {
            ScimNumericDate.RequireNumber(occurred);
        }

        var expires = ScimNumericDate.OptionalBoundary(root, JwtRegisteredClaimNames.Exp);
        var starts = ScimNumericDate.OptionalBoundary(root, JwtRegisteredClaimNames.Nbf);
        var now = ScimNumericDate.Seconds(policy.Clock.GetUtcNow());
        var skew = policy.ClockSkew.Ticks / (decimal)TimeSpan.TicksPerSecond;
        if (skew < 0
            || (expires is { } expiration && starts?.CompareTo(expiration) > 0)
            || starts?.CompareTo(ScimNumericDate.FromSeconds(now + skew)) > 0
            || expires?.CompareTo(ScimNumericDate.FromSeconds(now - skew)) <= 0)
        {
            throw Invalid();
        }
    }

    private static bool ValidSubject(
        string? uri
    ) => !string.IsNullOrEmpty(uri)
        && uri[0] == '/'
        && !uri.StartsWith("//", StringComparison.Ordinal)
        && !uri.Contains('\\')
        && !uri.Contains('?')
        && !uri.Contains('#')
        && Ascii.IsValid(uri)
        && Uri.IsWellFormedUriString(uri, UriKind.Relative)
        && !Uri
            .UnescapeDataString(uri)
            .Split('/')
            .Any(part => part is "." or "..");
}
