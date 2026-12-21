namespace Doka.Scim.Protocol.Async;

/// <summary>Signs and verifies explicitly typed compact SCIM SETs using a trusted per-binding JOSE policy.</summary>
[PublicAPI]
public static partial class ScimSetCodec
{
    private static readonly JsonWebTokenHandler s_handler = new()
    {
        SetDefaultTimesOnTokenCreation = false,
        MapInboundClaims = false,
    };

    /// <summary>
    ///     Constructs a distinct SET with an immutable transaction, subject and authorized event payload.
    /// </summary>
    public static string Sign(
        string issuer,
        string audience,
        string? transactionId,
        string subjectUri,
        JsonObject events,
        DateTimeOffset issuedAt,
        SigningCredentials signing
    )
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(audience);
        ArgumentNullException.ThrowIfNull(subjectUri);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(signing);

        return Sign(
            issuer,
            audience,
            transactionId,
            subjectUri,
            events,
            issuedAt,
            null,
            signing);
    }

    /// <summary>Signs a SET with distinct issuance and known event times at their original precision.</summary>
    public static string Sign(
        string issuer,
        string audience,
        string? transactionId,
        string subjectUri,
        JsonObject events,
        DateTimeOffset issuedAt,
        DateTimeOffset? eventTime,
        SigningCredentials signing
    )
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(audience);
        ArgumentNullException.ThrowIfNull(subjectUri);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(signing);

        return Sign(
            issuer,
            audience,
            transactionId,
            subjectUri,
            events,
            issuedAt,
            eventTime,
            signing,
            null);
    }

    /// <summary>Signs a SET with the subject identifiers authorized for the exact resource and recipient.</summary>
    public static string Sign(
        string issuer,
        string audience,
        string? transactionId,
        string subjectUri,
        JsonObject events,
        DateTimeOffset issuedAt,
        DateTimeOffset? eventTime,
        SigningCredentials signing,
        ScimSetEventPolicy? subjectPolicy
    )
    {
        ArgumentNullException.ThrowIfNull(subjectUri);
        ArgumentException.ThrowIfNullOrEmpty(issuer);
        ArgumentException.ThrowIfNullOrEmpty(audience);
        if (transactionId is { Length: 0 })
        {
            throw new ArgumentException("Expected a nonempty transaction identifier.", nameof(transactionId));
        }

        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(signing);
        if ((transactionId is null && events.ContainsKey(ScimEventUris.AsyncResponse))
            || !ValidSubject(subjectUri)
            || HasForbiddenDeleteDescription(events.ContainsKey)
            || events.Count == 0
            || events.Any(item
                => item.Value is not JsonObject payload
                || payload.ContainsKey(ScimSetClaims.SubjectId)
                || !Uri.IsWellFormedUriString(item.Key, UriKind.Absolute))
            || signing.Algorithm == SecurityAlgorithms.None)
        {
            throw new ArgumentException("Invalid signed security event envelope.");
        }

        var subject = Subject(subjectUri, subjectPolicy);
        var claims = new JsonObject
        {
            [JwtRegisteredClaimNames.Iss] = issuer,
            [JwtRegisteredClaimNames.Aud] = audience,
            [JwtRegisteredClaimNames.Jti] = Guid
                .NewGuid()
                .ToString("N"),
            [JwtRegisteredClaimNames.Iat] = ScimNumericDate.Seconds(issuedAt),
            [ScimSetClaims.SubjectId] = subject,
            [ScimSetClaims.Events] = events.DeepClone(),
        };

        if (eventTime is { } occurred)
        {
            claims[ScimSetClaims.TimeOfEvent] = ScimNumericDate.Seconds(occurred);
        }

        if (transactionId is not null)
        {
            claims[ScimSetClaims.TransactionId] = transactionId;
        }

        var encoded = JsonSerializer.SerializeToElement(claims);
        var subjectId = (string?)subject[ScimAttributeNames.Id];
        foreach (var item in encoded
            .GetProperty(ScimSetClaims.Events)
            .EnumerateObject())
        {
            if (ScimSetEventPolicy.KnownPayloadMatches(item.Name, item.Value, subjectPolicy, subjectId) == false)
            {
                throw new ArgumentException("Invalid signed security event envelope.", nameof(events));
            }
        }

        return s_handler.CreateToken(
            encoded.GetRawText(),
            signing,
            new Dictionary<string, object> { [JwtHeaderParameterNames.Typ] = ScimJoseValues.SecurityEventJwt });
    }

    /// <summary>Checks the authorized signer, algorithm, issuer, audience, type and required SCIM claims.</summary>
    public static Task<JsonElement> VerifyAsync(
        string token,
        string issuer,
        string audience,
        SecurityKey verificationKey,
        string algorithm = SecurityAlgorithms.EcdsaSha256,
        int maxBytes = 10485760,
        ScimSetEventPolicy? eventPolicy = null
    )
    {
        try
        {
            ArgumentNullException.ThrowIfNull(token);
            ArgumentNullException.ThrowIfNull(issuer);
            ArgumentNullException.ThrowIfNull(audience);
            ArgumentNullException.ThrowIfNull(verificationKey);
            ArgumentNullException.ThrowIfNull(algorithm);

            return Task.FromResult(
                Verify(
                    token,
                    issuer,
                    audience,
                    verificationKey,
                    algorithm,
                    maxBytes,
                    eventPolicy ?? new ScimSetEventPolicy()));
        }

        // WHY: Catch-all boundary of the Task contract: every verification failure, including argument checks, is
        // reported through the returned task instead of being thrown synchronously from the call.
        catch (Exception error)
        {
            return Task.FromException<JsonElement>(error);
        }
    }

    private static JsonObject Subject(
        string uri,
        ScimSetEventPolicy? policy
    )
    {
        var subject = new JsonObject
        {
            [ScimSubjectIdentifiers.Format] = ScimSubjectIdentifiers.ScimFormat,
            [ScimSubjectIdentifiers.Uri] = uri,
        };

        if (policy?.SelectOutboundIdentifiers?.Invoke(uri) is { } identifiers)
        {
            foreach (var member in identifiers)
            {
                if (subject.ContainsKey(member.Key)
                    || member.Value is null
                    || !ValidIdentifier(member.Key, JsonSerializer.SerializeToElement(member.Value), policy))
                {
                    throw new ArgumentException("Invalid or unauthorized SET subject identifier.", nameof(policy));
                }

                subject.Add(member.Key, member.Value.DeepClone());
            }
        }

        return subject;
    }

    internal static bool MediaType(
        string? type,
        string shortName
    ) => string.Equals(type, shortName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(type, "application/" + shortName, StringComparison.OrdinalIgnoreCase);

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        null,
        "Invalid security event token.");
}
