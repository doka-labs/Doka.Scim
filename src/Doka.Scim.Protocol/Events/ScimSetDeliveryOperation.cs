namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Serves one RFC 8935 push receipt or RFC 8936 poll with durable receipts and current feed permissions, without
///     depending on a transport.
/// </summary>
internal static class ScimSetDeliveryOperation
{
    /// <summary>
    ///     Authorizes the feed operation, checks method and media type, and receives a pushed SET or answers a
    ///     poll.
    /// </summary>
    internal static async Task<ScimSetDeliveryOutcome> ExecuteAsync(
        ScimOperationContext context,
        ScimSetDeliveryRequest request,
        CancellationToken cancellationToken
    )
    {
        var service = context.Services.GetRequiredService<ScimSetFeedService>();
        var operation = request.Push
            ? ScimSetFeedOperation.Receive
            : ScimSetFeedOperation.Poll;

        var grant = await service
            .AuthorizeAsync(context.Caller, request.FeedId, operation, cancellationToken)
            .ConfigureAwait(false);

        ScimAccessEvidence.Bind(context, grant.Feed.Scope.TenantId, grant.Feed.Scope.SourceId);
        if (request.Method != ScimHttpMethods.Post)
        {
            return new ScimSetDeliveryOutcome
            {
                Answer = ScimSetDeliveryAnswer.Method,
                Allow = "POST, OPTIONS",
            };
        }

        var expected = request.Push
            ? "application/secevent+jwt"
            : "application/json";

        if (!NetMediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || !string.Equals(type.MediaType, expected, StringComparison.OrdinalIgnoreCase))
        {
            return new ScimSetDeliveryOutcome
            {
                Answer = ScimSetDeliveryAnswer.UnsupportedMediaType,
                Accept = expected,
            };
        }

        var bytes = await request
            .ReadBodyAsync(cancellationToken)
            .ConfigureAwait(false);

        var feed = new Feed(context.Caller, request.FeedId, operation, grant);
        if (request.Push)
        {
            await StorePushAsync(service, feed, bytes, cancellationToken)
                .ConfigureAwait(false);

            return new ScimSetDeliveryOutcome { Answer = ScimSetDeliveryAnswer.Accepted };
        }

        var result = await PollAsync(context, service, feed, request, bytes, cancellationToken)
            .ConfigureAwait(false);

        return new ScimSetDeliveryOutcome
        {
            Answer = ScimSetDeliveryAnswer.Polled,
            Result = result,
        };
    }

    /// <summary>Stores a pushed SET under a push binding that did not change during receipt.</summary>
    private static async Task StorePushAsync(
        ScimSetFeedService service,
        Feed feed,
        ReadOnlyMemory<byte> bytes,
        CancellationToken cancellationToken
    )
    {
        var current = await service
            .AuthorizeAsync(feed.Caller, feed.FeedId, feed.Operation, cancellationToken)
            .ConfigureAwait(false);

        if (!current.HasSameDisclosure(feed.Grant))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The push binding changed during receipt.");
        }

        if (bytes.Span.IndexOfAnyExceptInRange((byte)33, (byte)126) >= 0)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.BadRequest, null, "Invalid compact SET.");
        }

        await service
            .StoreAsync(current, Encoding.ASCII.GetString(bytes.Span), true, null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Applies the acknowledgments and errors of a poll and answers with the available SETs, waiting for new
    ///     ones up to the poll timeout unless the poll returns immediately.
    /// </summary>
    private static async Task<JsonObject> PollAsync(
        ScimOperationContext context,
        ScimSetFeedService service,
        Feed feed,
        ScimSetDeliveryRequest request,
        ReadOnlyMemory<byte> bytes,
        CancellationToken cancellationToken
    )
    {
        var poll = ScimSetPoll.Read(bytes);
        if (!poll.Errors.IsEmpty
            && !HasContentLanguage(request.ContentLanguage))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                null,
                "Invalid or missing content language.");
        }

        var options = context.Services.GetRequiredService<ScimSetTransportOptions>();
        var store = context.Services.GetRequiredService<IScimSetStore>();
        var clock = context.Services.GetRequiredService<TimeProvider>();
        var started = clock.GetTimestamp();

        // WHY: RFC 8936 section 2.2 places no limit on the number of SETs when maxEvents is omitted. The page still
        // ends at the byte limit, which the reply signals with moreAvailable instead of dropping SETs.
        // https://www.rfc-editor.org/rfc/rfc8936#section-2.2
        var maximum = poll.MaximumEvents is { } requested
            ? Math.Min(requested, options.MaximumItems)
            : int.MaxValue - 1;

        while (true)
        {
            var current = await service
                .AuthorizeAsync(feed.Caller, feed.FeedId, feed.Operation, cancellationToken)
                .ConfigureAwait(false);

            if (!current.HasSameFeed(feed.Grant))
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "The feed is unavailable.");
            }

            var page = await store
                .PollAsync(
                    current.Feed,
                    poll,
                    maximum,
                    options.MaximumBytes,
                    item => service.TryOpen(current, false, item),
                    cancellationToken)
                .ConfigureAwait(false);

            if (!poll.Acknowledged.IsEmpty
                || !poll.Errors.IsEmpty)
            {
                poll = poll with
                {
                    Acknowledged = [],
                    Errors = poll.Errors.Clear(),
                };
            }

            var remaining = options.PollTimeout - clock.GetElapsedTime(started);
            if (poll.ReturnImmediately
                || remaining <= TimeSpan.Zero
                || page.MoreAvailable
                || page.Sets.Count != 0)
            {
                return await ReleaseAsync(service, feed, current, page, cancellationToken)
                    .ConfigureAwait(false);
            }

            await Task
                .Delay(
                    remaining < TimeSpan.FromMilliseconds(250)
                        ? remaining
                        : TimeSpan.FromMilliseconds(250),
                    clock,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Builds the poll result once the current authorization still releases the polled SETs.</summary>
    private static async Task<JsonObject> ReleaseAsync(
        ScimSetFeedService service,
        Feed feed,
        ScimSetFeedGrant current,
        ScimSetPollPage page,
        CancellationToken cancellationToken
    )
    {
        var release = await service
            .AuthorizeAsync(feed.Caller, feed.FeedId, feed.Operation, cancellationToken)
            .ConfigureAwait(false);

        if (!release.HasSameFeed(current))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "The feed is unavailable.");
        }

        if (!release.HasSameDisclosure(current)
            || release.Feed.Scope.ActorId != current.Feed.Scope.ActorId)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The poll result is unavailable under the current disclosure policy.");
        }

        var sets = new JsonObject();
        foreach (var (id, compact) in page.Sets)
        {
            sets.Add(id, compact);
        }

        var result = new JsonObject { [ScimSetDeliveryMembers.Sets] = sets };
        if (page.MoreAvailable)
        {
            result[ScimSetDeliveryMembers.MoreAvailable] = true;
        }

        return result;
    }

    private static bool HasContentLanguage(
        string?[] values
    )
    {
        var found = false;
        foreach (var value in values)
        {
            var line = value.AsSpan();
            foreach (var range in line.Split(','))
            {
                var tag = line[range]
                    .Trim(" \t");

                if (tag.IsEmpty)
                {
                    continue;
                }

                if (!ScimIdentityLocale.IsLanguageTag(tag.ToString()))
                {
                    return false;
                }

                found = true;
            }
        }

        return found;
    }

    /// <summary>The caller, the addressed feed and the grant the first authorization returned.</summary>
    private sealed record Feed(
        ClaimsPrincipal Caller,
        string FeedId,
        ScimSetFeedOperation Operation,
        ScimSetFeedGrant Grant
    );
}
