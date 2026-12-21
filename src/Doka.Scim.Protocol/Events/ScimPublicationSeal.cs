namespace Doka.Scim.Protocol.Events;

/// <summary>Signs, verifies, encrypts and protects one prepared publication for its feed.</summary>
internal static class ScimPublicationSeal
{
    /// <summary>Seals the events of one change for the feed under the agreement that covers them.</summary>
    internal static async Task<ScimPreparedPublication> SealAsync(
        ScimSetFeedGrant grant,
        string agreement,
        IReadOnlyList<string> paths,
        string transaction,
        DateTimeOffset? occurred,
        string subject,
        JsonObject events,
        IDataProtectionProvider protection,
        TimeProvider clock,
        ScimSetEventPolicy? subjectPolicy = null
    )
    {
        var signed = ScimSetCodec.Sign(
            grant.Feed.Issuer,
            grant.Feed.Audience,
            transaction,
            subject,
            events,
            clock.GetUtcNow(),
            occurred,
            grant.PublisherCredentials ?? throw new InvalidOperationException("Missing authorized event signing key."),
            subjectPolicy ?? ScimOutboundSubject.ForFeed(grant, subject));

        var claims = await ScimSetCodec
            .VerifyAsync(
                signed,
                grant.Feed.Issuer,
                grant.Feed.Audience,
                grant.VerificationKey,
                grant.SigningAlgorithm,
                eventPolicy: grant.EventPolicy)
            .ConfigureAwait(false);

        var id = claims
            .GetProperty(JwtRegisteredClaimNames.Jti)
            .GetRequiredString();

        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(claims.GetRawText())));
        var token = grant.Encryption?.Encrypt(signed) ?? signed;
        var bytes = ScimSetProtection
            .Protector(protection, grant.Feed, false, id)
            .Protect(Encoding.ASCII.GetBytes(token));

        return new ScimPreparedPublication(
            grant.Feed,
            id,
            bytes,
            digest,
            null,
            paths,
            agreement,
            token.Length);
    }
}
