namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimSetFeedService
{
    internal async Task<string> StoreAsync(
        ScimSetFeedGrant grant,
        string token,
        bool incoming,
        string? expectedId,
        CancellationToken cancellationToken
    )
    {
        var claims = await VerifyAsync(grant, token)
            .ConfigureAwait(false);

        if (!incoming)
        {
            ScimOutboundSubject.AuthorizeOriginal(grant, claims.GetProperty(ScimSetClaims.SubjectId));
        }

        return await StoreVerifiedAsync(
                grant,
                token,
                incoming,
                claims,
                expectedId,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private Task<JsonElement> VerifyAsync(
        ScimSetFeedGrant grant,
        string token
    )
    {
        var feed = grant.Feed;

        return grant.Encryption is null
            ? ScimSetCodec.VerifyAsync(
                token,
                feed.Issuer,
                feed.Audience,
                grant.VerificationKey,
                grant.SigningAlgorithm,
                _options.MaximumBytes,
                grant.EventPolicy)
            : grant.Encryption.VerifyAsync(
                token,
                feed.Issuer,
                feed.Audience,
                grant.VerificationKey,
                grant.SigningAlgorithm,
                _options.MaximumBytes,
                grant.EventPolicy);
    }

    private async Task<string> StoreVerifiedAsync(
        ScimSetFeedGrant grant,
        string token,
        bool incoming,
        JsonElement claims,
        string? expectedId,
        ScimApplicationEffect? effect,
        CancellationToken cancellationToken
    )
    {
        if (token.Length > _options.MaximumBytes)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ContentTooLarge,
                null,
                "The security event exceeds the transport limit.");
        }

        var feed = grant.Feed;
        var id = claims
            .GetProperty(JwtRegisteredClaimNames.Jti)
            .GetRequiredString();

        if (expectedId is not null
            && id != expectedId)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                null,
                "The received token identifier is inconsistent.");
        }

        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(claims.GetRawText())));
        var item = new ScimSetItem(
            id,
            ScimSetProtection
                .Protector(_protection, feed, incoming, id)
                .Protect(Encoding.ASCII.GetBytes(token)),
            token.Length,
            claims
                .GetProperty(ScimSetClaims.SubjectId)
                .GetProperty(ScimSubjectIdentifiers.Uri)
                .GetString(),
            claims.TryGetProperty(ScimSetClaims.TransactionId, out var txn)
                ? txn.GetString()
                : null);

        if (!incoming)
        {
            var events = claims.GetProperty(ScimSetClaims.Events);
            if (effect is null
                && (events.TryGetProperty(ScimEventUris.Activate, out _)
                    || events.TryGetProperty(ScimEventUris.Deactivate, out _)))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    null,
                    "Publication requires a confirmed application effect.");
            }

            var subjectUri = item.SubjectUri
                ?? throw new ScimProtocolException(ScimHttpStatusCodes.BadRequest, null, "Missing SET subject URI.");

            var scope = grant.Feed.Scope;
            var type = ScimServiceBase.ResolveSubjectType(subjectUri, scope.MembershipTypes, scope.ServiceBase);
            var resourceId = EventResourceId(type, events, claims.GetProperty(ScimSetClaims.SubjectId), subjectUri);
            var creation = events.TryGetProperty(ScimEventUris.CreateFull, out _)
                || events.TryGetProperty(ScimEventUris.CreateNotice, out _);

            item = item with
            {
                AnnouncesDeletion = events.TryGetProperty(ScimEventUris.Delete, out _),
                RemovesFromFeed = events.TryGetProperty(ScimEventUris.FeedRemove, out _),
                Prerequisites =
                grant.ResolvePrerequisites?.Invoke(claims)
                ?? GroupPrerequisites(scope, type, subjectUri, resourceId, events),
                CreatedResource = creation
                    ? resourceId
                    : null,
            };
        }

        if (effect is not null)
        {
            return await LifecycleAcceptanceStore()
                .AcceptAsync(feed, effect, item, digest, cancellationToken)
                .ConfigureAwait(false);
        }

        await _store
            .StageAsync(feed, incoming, item, digest, cancellationToken)
            .ConfigureAwait(false);

        return id;
    }

    private IScimLifecycleAcceptanceStore LifecycleAcceptanceStore() => _store as IScimLifecycleAcceptanceStore
        ?? throw new InvalidOperationException("Missing durable lifecycle acceptance store.");
}
