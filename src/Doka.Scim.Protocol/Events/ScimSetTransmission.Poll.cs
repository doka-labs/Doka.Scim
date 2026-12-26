namespace Doka.Scim.Protocol.Events;

internal sealed partial class ScimSetTransmission
{
    /// <summary>
    ///     Polls a remote source, verifies each token, durably records accepted events, and acknowledges the exact
    ///     outcomes.
    /// </summary>
    internal Task<int> CollectAsync(
        ClaimsPrincipal caller,
        string feedId,
        bool returnImmediately,
        CancellationToken cancellationToken
    )
    {
        var evidence = new ScimAccessEvidence();

        return _trail.ObserveAsync(
            CallOf(caller, ScimAccessOperations.Collect, ScimHttpStatusCodes.Ok),
            evidence,
            () => CollectAsync(caller, feedId, returnImmediately, evidence, cancellationToken),
            cancellationToken);
    }

    private async Task<int> CollectAsync(
        ClaimsPrincipal caller,
        string feedId,
        bool returnImmediately,
        ScimAccessEvidence evidence,
        CancellationToken cancellationToken
    )
    {
        var grant = await _service
            .AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Collect, cancellationToken)
            .ConfigureAwait(false);

        evidence.Bind(grant.Feed.Scope);

        var request = new ScimSetPoll(
            _options.MaximumItems,
            returnImmediately,
            [],
            ImmutableDictionary<string, string>.Empty);

        using var document = await PollAsync(grant, request, cancellationToken)
            .ConfigureAwait(false);

        var accepted = ImmutableArray.CreateBuilder<string>();
        var errors = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        var sets = ReadSets(document, _options.MaximumItems);
        foreach (var item in sets.EnumerateObject())
        {
            var current = await CurrentGrantAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                if (item.Value.ValueKind != JsonValueKind.String)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        null,
                        "Invalid token representation.");
                }

                await _service
                    .StoreAsync(current, item.Value.GetRequiredString(), true, item.Name, cancellationToken)
                    .ConfigureAwait(false);

                accepted.Add(item.Name);
            }
            catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.BadRequest)
            {
                errors.Add(
                    item.Name,
                    (error as ScimSetValidationException)?.ErrorCode ?? ScimSetErrorCodes.InvalidRequest);
            }
        }

        if (accepted.Count > 0
            || errors.Count > 0)
        {
            var current = await CurrentGrantAsync(cancellationToken)
                .ConfigureAwait(false);

            using var acknowledgment = await PollAsync(
                    current,
                    new ScimSetPoll(0, true, accepted.ToImmutable(), errors.ToImmutable()),
                    cancellationToken)
                .ConfigureAwait(false);

            _ = ReadSets(acknowledgment, 0);
        }

        return accepted.Count;

        async Task<ScimSetFeedGrant> CurrentGrantAsync(
            CancellationToken innerCancellationToken
        )
        {
            var current = await _service
                .AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Collect, innerCancellationToken)
                .ConfigureAwait(false);

            if (!current.HasSameDisclosure(grant)
                || current.Peer?.Endpoint.OriginalString != grant.Peer?.Endpoint.OriginalString)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    null,
                    "The poll binding changed during collection.");
            }

            return current;
        }
    }

    private async Task<JsonDocument> PollAsync(
        ScimSetFeedGrant grant,
        ScimSetPoll poll,
        CancellationToken cancellationToken
    )
    {
        using var request = await RequestAsync(
                grant,
                poll
                    .ToDocument()
                    .ToJsonString(),
                "application/json",
                !poll.Errors.IsEmpty,
                cancellationToken)
            .ConfigureAwait(false);

        using var client = _client();
        using var response = await client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode != HttpStatusCode.OK
            || !string.Equals(
                response.Content.Headers.ContentType?.MediaType,
                "application/json",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpRequestException(
                "The peer returned an invalid SET poll response.",
                null,
                response.StatusCode);
        }

        await response
            .Content
            .LoadIntoBufferAsync(_options.MaximumBytes, cancellationToken)
            .ConfigureAwait(false);

        var bytes = await response
            .Content
            .ReadAsByteArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return ScimJsonInput.Read(bytes, 64);
        }
        catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.BadRequest)
        {
            throw InvalidPeer();
        }
    }

    private static JsonElement ReadSets(
        JsonDocument document,
        int maximum
    )
    {
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(ScimSetDeliveryMembers.Sets, out var sets)
            || sets.ValueKind != JsonValueKind.Object
            || sets.GetPropertyCount() > maximum
            || (root.TryGetProperty(ScimSetDeliveryMembers.MoreAvailable, out var more)
                && more.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
        {
            throw InvalidPeer();
        }

        foreach (var item in sets.EnumerateObject())
        {
            if (item.NameEquals(string.Empty))
            {
                throw InvalidPeer();
            }
        }

        return sets;
    }
}
