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
    private readonly ScimAccessTrail _trail;

    /// <summary>Creates the sender and receiver of one scope.</summary>
    /// <param name="service">The feed service that authorizes and stores the events.</param>
    /// <param name="pushes">The store of push attempts.</param>
    /// <param name="options">The transport limits.</param>
    /// <param name="clock">The clock of attempt deadlines.</param>
    /// <param name="client">Creates the client of one exchange; the caller disposes it.</param>
    /// <param name="startPush">Starts the trace of one push attempt under the trace that handed it over.</param>
    /// <param name="trail">Records every exchange for the access audit of the host.</param>
    internal ScimSetTransmission(
        ScimSetFeedService service,
        IScimPushStore pushes,
        ScimSetTransportOptions options,
        TimeProvider clock,
        Func<HttpClient> client,
        Func<string?, IDisposable?> startPush,
        ScimAccessTrail trail
    )
    {
        _service = service;
        _pushes = pushes;
        _options = options;
        _clock = clock;
        _client = client;
        _startPush = startPush;
        _trail = trail;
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
        catch (HttpRequestException error) when (error.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError
            or HttpRequestError.ProxyTunnelError)
        {
            // WHY: .NET reports these errors only while it sets up a connection or a proxy tunnel, before a byte of the
            // request leaves the host. The receiver cannot have the event, so a retry risks no duplicate. A
            // connection that breaks later reports another error and keeps the unknown outcome.
            // https://learn.microsoft.com/dotnet/api/system.net.http.httprequesterror
            delivery.Result = ScimPushResult.Transient;
            delivery.Sending = false;
            throw;
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            delivery.Result = ScimPushResult.Blocked;
            delivery.Sending = false;
            throw;
        }
        catch (ScimProtocolException error) when (!delivery.Sending)
        {
            delivery.Refuse(error.Status);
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

            delivery.Attempt = delivery.Attempt with
            {
                Failure = delivery.Failure(
                    cancellationToken.IsCancellationRequested,
                    timer.IsCancellationRequested),
            };

            await FinishAsync(caller, grant, policy, delivery)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Stores the outcome of an attempt and records the exchange for the access audit.</summary>
    private async Task FinishAsync(
        ClaimsPrincipal caller,
        ScimSetFeedGrant grant,
        ScimPushPolicy policy,
        Delivery delivery
    )
    {
        try
        {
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
        finally
        {
            await _trail
                .RecordAsync(
                    CallOf(caller, ScimAccessOperations.Push, null),
                    delivery.Outcome,
                    delivery.Status,
                    ScimAccessEvidence.Of(grant.Feed.Scope))
                .ConfigureAwait(false);
        }
    }

    private static ScimAccessCall CallOf(
        ClaimsPrincipal caller,
        string operation,
        int? answeredStatus
    ) => new(
        ScimAccessOrigin.Delivery,
        Guid.NewGuid(),
        operation,
        caller.Identities.Any(identity => identity.IsAuthenticated),
        answeredStatus);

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
        delivery.Status = (int)response.StatusCode;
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

        /// <summary>Gets or sets the status of the receiver's response, or null without one.</summary>
        internal int? Status { get; set; }

        /// <summary>Gets what the access audit records about the exchange.</summary>
        internal string Outcome => this switch
        {
            { Result: ScimPushResult.Confirmed } => ScimAccessOutcomes.Accepted,
            { RefusedStatus: { } refused } => ScimAccessOutcomes.Of(refused),
            { Status: >= ScimHttpStatusCodes.BadRequest and var answered } => ScimAccessOutcomes.Of(answered),
            { Attempt.Failure: ScimPushFailure.Canceled } => ScimAccessOutcomes.Canceled,
            { Sending: false } => ScimAccessOutcomes.TechnicalFailure,
            _ => ScimAccessOutcomes.Unknown,
        };

        private bool Refused { get; set; }
        private int? RefusedStatus { get; set; }

        /// <summary>Records that the host or the provider refused the event before a byte of it was sent.</summary>
        internal void Refuse(
            int status
        )
        {
            RefusedStatus = status;
            if (status is ScimHttpStatusCodes.Unauthorized
                or ScimHttpStatusCodes.Forbidden
                or ScimHttpStatusCodes.NotFound)
            {
                Result = ScimPushResult.Blocked;
            }
        }

        /// <summary>Names why the attempt ended without an answer that decided its result.</summary>
        internal ScimPushFailure? Failure(
            bool canceled,
            bool timedOut
        )
        {
            if (Result == ScimPushResult.Confirmed)
            {
                return null;
            }

            if (!Sending)
            {
                return ScimPushFailure.NotSent;
            }

            if (Refused)
            {
                return null;
            }

            if (canceled)
            {
                return ScimPushFailure.Canceled;
            }

            if (timedOut)
            {
                return ScimPushFailure.Timeout;
            }

            return Status is null
                ? ScimPushFailure.NoAnswer
                : null;
        }

        /// <summary>Classifies an answer other than HTTP 202 and reads the retry time it asks for.</summary>
        internal void Classify(
            HttpResponseMessage response,
            DateTimeOffset received
        )
        {
            Refused = true;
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
