namespace Doka.Scim.Protocol.Events;

/// <summary>Signs, verifies, encrypts and protects one prepared publication for its feed.</summary>
internal static class ScimPublicationSeal
{
    /// <summary>Verifies a signed event of the feed before its encryption, as its recipient would.</summary>
    internal static JsonElement VerifySigned(
        ScimSetFeedGrant grant,
        string signed,
        int maximumBytes
    ) => ScimSetCodec.Verify(
        signed,
        grant.Feed.Issuer,
        grant.Feed.Audience,
        grant.VerificationKey,
        grant.SigningAlgorithm,
        maximumBytes,
        grant.EventPolicy);

    /// <summary>Seals the events of one change for the feed under the agreement that covers them.</summary>
    internal static ScimPreparedPublication Seal(
        ScimSetFeedGrant grant,
        string agreement,
        IReadOnlyList<string> paths,
        string transaction,
        DateTimeOffset? occurred,
        string subject,
        JsonObject events,
        IDataProtectionProvider protection,
        TimeProvider clock,
        ScimSetEventPolicy? subjectPolicy,
        CancellationToken cancellationToken
    )
    {
        // WHY: Signing, verification and encryption are processor work without a token of their own, so a canceled
        // unit stops here, before the next event.
        cancellationToken.ThrowIfCancellationRequested();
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

        var claims = VerifySigned(grant, signed, ScimSetTransportOptions.DefaultMaximumBytes);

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
