using System.Net.Http.Headers;

namespace Doka.Scim.Protocol.Events;

/// <summary>
///     RFC 8935 push sender and RFC 8936 polling receiver for previously authorized TLS peers, over a client that the
///     channel supplies.
/// </summary>
internal sealed partial class ScimSetTransmission
{
    private readonly Func<HttpClient> _client;
    private readonly TimeProvider _clock;
    private readonly ScimSetTransportOptions _options;
    private readonly IScimPushStore _pushes;
    private readonly ScimSetFeedService _service;
    private readonly Func<string?, IDisposable?> _startPush;

    /// <summary>Creates the sender and receiver of one scope.</summary>
    /// <param name="service">The feed service that authorizes and stores the events.</param>
    /// <param name="pushes">The store of push attempts.</param>
    /// <param name="options">The transport limits.</param>
    /// <param name="clock">The clock of attempt deadlines.</param>
    /// <param name="client">Creates the client of one exchange; the caller disposes it.</param>
    /// <param name="startPush">Starts the trace of one push attempt under the trace that handed it over.</param>
    internal ScimSetTransmission(
        ScimSetFeedService service,
        IScimPushStore pushes,
        ScimSetTransportOptions options,
        TimeProvider clock,
        Func<HttpClient> client,
        Func<string?, IDisposable?> startPush
    )
    {
        _service = service;
        _pushes = pushes;
        _options = options;
        _clock = clock;
        _client = client;
        _startPush = startPush;
    }

    /// <summary>Sends one outstanding original. Only an empty HTTP 202 can confirm the delivery.</summary>
    internal async Task<bool> SendNextAsync(
        ClaimsPrincipal caller,
        string feedId,
        CancellationToken cancellationToken
    )
    {
        var grant = await _service
            .AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Transmit, cancellationToken)
            .ConfigureAwait(false);

        var policy = grant.PushPolicy ?? new ScimPushPolicy("default", grant.Feed.ReceiverId, "default-v1");
        var attempt = await _pushes
            .BeginAsync(grant.Feed, policy, cancellationToken)
            .ConfigureAwait(false);

        if (attempt is null)
        {
            return false;
        }

        using var activity = _startPush(attempt.TraceParent);
        using var timer = new CancellationTokenSource(policy.AttemptTimeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timer.Token, cancellationToken);
        await ArmAsync(timer, attempt.Deadline - _clock.GetUtcNow(), policy.AttemptTimeout)
            .ConfigureAwait(false);

        var delivery = new Delivery(attempt);
        try
        {
            return await DeliverAsync(caller, feedId, grant, delivery, linked.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (timer.IsCancellationRequested
            && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The SET push attempt exceeded its time limit.", error);
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.NameResolutionError)
        {
            delivery.Result = ScimPushResult.Transient;
            throw;
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            delivery.Result = ScimPushResult.Blocked;
            throw;
        }
        catch (ScimProtocolException error) when (!delivery.Sending
            && error.Status is ScimHttpStatusCodes.Unauthorized
                or ScimHttpStatusCodes.Forbidden
                or ScimHttpStatusCodes.NotFound)
        {
            delivery.Result = ScimPushResult.Blocked;
            throw;
        }
        finally
        {
            if (delivery.Attempt.ObservedAt is null)
            {
                delivery.Attempt = delivery.Attempt with { ObservedAt = _clock.GetUtcNow() };
            }

            if (delivery is { Sending: false, Result: ScimPushResult.Unknown })
            {
                delivery.Result = ScimPushResult.Transient;
            }

            await _pushes
                .FinishAsync(
                    grant.Feed,
                    policy,
                    delivery.Attempt,
                    delivery.Result,
                    delivery.RetryAfter,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Limits the attempt to its timeout or to the remaining time before its deadline.</summary>
    private static async Task ArmAsync(
        CancellationTokenSource timer,
        TimeSpan remaining,
        TimeSpan attemptTimeout
    )
    {
        if (remaining <= TimeSpan.Zero)
        {
            await timer
                .CancelAsync()
                .ConfigureAwait(false);
        }
        else
        {
            timer.CancelAfter(
                remaining < attemptTimeout
                    ? remaining
                    : attemptTimeout);
        }
    }

    /// <summary>
    ///     Sends the original under the current push binding and confirms it on an empty HTTP 202. Records the
    ///     outcome of any other answer before it throws.
    /// </summary>
    private async Task<bool> DeliverAsync(
        ClaimsPrincipal caller,
        string feedId,
        ScimSetFeedGrant grant,
        Delivery delivery,
        CancellationToken cancellationToken
    )
    {
        var current = await _service
            .AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Transmit, cancellationToken)
            .ConfigureAwait(false);

        if (!current.HasSameDisclosure(grant)
            || current.PushPolicy?.Revision != grant.PushPolicy?.Revision
            || current.PushPolicy?.InstallationId != grant.PushPolicy?.InstallationId
            || current.PushPolicy?.ReceiverCapacityId != grant.PushPolicy?.ReceiverCapacityId)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The push binding changed before transmission.");
        }

        using var request = await RequestAsync(
                current,
                _service.Open(current, false, delivery.Attempt.Item),
                "application/secevent+jwt",
                false,
                cancellationToken)
            .ConfigureAwait(false);

        using var client = _client();
        cancellationToken.ThrowIfCancellationRequested();
        delivery.Sending = true;
        using var response = await client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        var received = _clock.GetUtcNow();
        delivery.Attempt = delivery.Attempt with { ObservedAt = received };
        if (response.StatusCode != HttpStatusCode.Accepted)
        {
            delivery.Classify(response, received);
            if (response.StatusCode == HttpStatusCode.BadRequest
                && await ScimSetRejectionReader
                    .ReadAsync(response.Content, _options.MaximumBytes, cancellationToken)
                    .ConfigureAwait(false) is { } rejection)
            {
                throw rejection;
            }

            throw new HttpRequestException("The peer did not acknowledge the SET.", null, response.StatusCode);
        }

        await response
            .Content
            .LoadIntoBufferAsync(1, cancellationToken)
            .ConfigureAwait(false);

        if ((await response
                .Content
                .ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false)).Length
            != 0)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadGateway,
                null,
                "The peer sent an invalid delivery acknowledgment.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        delivery.Result = ScimPushResult.Confirmed;

        return true;
    }

    private static async Task<HttpRequestMessage> RequestAsync(
        ScimSetFeedGrant grant,
        string data,
        string mediaType,
        bool language,
        CancellationToken cancellationToken
    )
    {
        var peer = grant.Peer;
        if (peer is null
            || !peer.Endpoint.IsAbsoluteUri
            || peer.Endpoint.Scheme != "https"
            || ScimServiceBase.HasUserInfo(peer.Endpoint)
            || peer.Endpoint.Fragment.Length != 0)
        {
            throw new InvalidOperationException("SET delivery requires a trusted HTTPS peer.");
        }

        var request =
            new HttpRequestMessage(HttpMethod.Post, peer.Endpoint)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes(data)),
            };

        try
        {
            request.Content.Headers.ContentType = new NetMediaTypeHeaderValue(mediaType);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (language)
            {
                request.Content.Headers.ContentLanguage.Add("en");
            }

            await peer
                .Authenticate(request, cancellationToken)
                .ConfigureAwait(false);

            if (request.RequestUri != peer.Endpoint
                || request.Method != HttpMethod.Post)
            {
                throw new InvalidOperationException("The feed endpoint changed during authentication.");
            }

            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    private static ScimProtocolException InvalidPeer() => new(
        ScimHttpStatusCodes.BadGateway,
        null,
        "The SET poll document from the peer is invalid.");

    /// <summary>The outcome of one push attempt as recorded when the attempt finishes.</summary>
    private sealed class Delivery
    {
        internal Delivery(
            ScimPushAttempt attempt
        )
        {
            Attempt = attempt;
        }

        internal ScimPushAttempt Attempt { get; set; }
        internal ScimPushResult Result { get; set; } = ScimPushResult.Unknown;
        internal DateTimeOffset? RetryAfter { get; private set; }
        internal bool Sending { get; set; }

        /// <summary>Classifies an answer other than HTTP 202 and reads the retry time it asks for.</summary>
        internal void Classify(
            HttpResponseMessage response,
            DateTimeOffset received
        )
        {
            Result = response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.RequestTimeout =>
                    ScimPushResult.Transient,
                HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError =>
                    ScimPushResult.Unknown,
                _ => ScimPushResult.Blocked,
            };

            if (Result is not (ScimPushResult.Transient or ScimPushResult.Unknown)
                || !response.Headers.NonValidated.TryGetValues(ScimHttpHeaders.RetryAfter, out var values))
            {
                return;
            }

            var raw = values.Count == 1
                ? values
                    .Single()
                    .Trim()
                : string.Empty;

            if (raw.Length != 0
                && raw.All(char.IsAsciiDigit))
            {
                RetryAfter = long.TryParse(
                        raw.TrimStart('0') is { Length: > 0 } digits
                            ? digits
                            : "0",
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var seconds)
                    && seconds <= (DateTimeOffset.MaxValue.UtcTicks - received.UtcTicks) / TimeSpan.TicksPerSecond
                        ? received.AddTicks(seconds * TimeSpan.TicksPerSecond)
                        : DateTimeOffset.MaxValue;
            }
            else if (RetryConditionHeaderValue.TryParse(raw, out var parsed)
                && parsed.Date is { } date)
            {
                RetryAfter = date;
            }
            else
            {
                Attempt = Attempt with { InvalidRetryAfter = true };
            }
        }
    }
}
