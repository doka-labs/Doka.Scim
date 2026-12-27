namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     Enforces the Idempotency-Key of a REST write (draft-ietf-httpapi-idempotency-key-header-09): a missing key of
///     a POST is 400, a key reused for a different request is 422, a retry while the first request has no receipt
///     is 409, and a retry after it answered receives the recorded status with the current representation.
/// </summary>
internal static partial class ScimRestIdempotency
{
    private const int MaximumKeyLength = 255;

    /// <summary>Runs a write under its idempotency key and answers its retries from the receipt.</summary>
    /// <param name="request">The write.</param>
    /// <param name="authorize">Requires the grant of the write and names the inventory its key belongs to.</param>
    /// <param name="write">Performs the write.</param>
    /// <param name="cancellationToken">Aborts the request.</param>
    /// <remarks>
    ///     An expired key counts as unseen, so a request that outlives its key can run next to the one that reserved
    ///     the key again. Each settles only its own reservation.
    /// </remarks>
    internal static async Task<ScimRestOutcome> RunAsync(
        ScimRestRequest request,
        Func<ScimRestRequest, CancellationToken, Task<ScimProvisioningScope>> authorize,
        Func<ScimRestRequest, CancellationToken, Task<ScimRestOutcome>> write,
        CancellationToken cancellationToken
    )
    {
        var key = Parse(request.IdempotencyKey);

        // WHY: The key belongs to the caller's tenant, source and client, and a caller that lost the grant receives
        // no recorded answer.
        var scope = await authorize(request, cancellationToken)
            .ConfigureAwait(false);

        var services = request.Context(request.Method)
            .Services;

        var store = services.GetService<IScimIdempotencyStore>()
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "Idempotent requests are unavailable.");

        var storageKey = Convert.ToHexStringLower(
            Hash([scope.TenantId, scope.SourceId, scope.ActorId, request.Channel.Prefix, key], default));

        var fingerprint = await FingerprintAsync(request, key, cancellationToken)
            .ConfigureAwait(false);

        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var reservation = new Reservation(services, store, storageKey, Guid.NewGuid(), request.CorrelationId);
        var held = await store
            .ReserveAsync(
                storageKey,
                reservation.Claim,
                fingerprint,
                clock.GetUtcNow() + request.Channel.IdempotencyRetention,
                cancellationToken)
            .ConfigureAwait(false);

        if (held is not null)
        {
            return await ReplayAsync(request, held, fingerprint, cancellationToken)
                .ConfigureAwait(false);
        }

        ScimRestOutcome outcome;
        try
        {
            outcome = await write(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (error.Status != ScimHttpStatusCodes.InternalServerError
            && !request.ResponseStarted())
        {
            outcome = ScimRestProblem.From(error, request.Channel);
        }
        catch
        {
            await SettleAsync(reservation, Receipt(request, null))
                .ConfigureAwait(false);

            throw;
        }

        await SettleAsync(reservation, Receipt(request, outcome))
            .ConfigureAwait(false);

        return outcome;
    }

    /// <summary>
    ///     Reads the key, which must be one Item Structured Field whose value is a String (RFC 9651 sections 3.3.3
    ///     and 4.2); parameters of the item are ignored.
    /// </summary>
    internal static string Parse(
        IReadOnlyList<string>? values
    )
    {
        if (values is null
            || values.Count == 0)
        {
            throw ScimRestProblemException.IdempotencyKeyMissing();
        }

        var key = ScimStructuredItem.Parse(values, out var text) switch
        {
            ScimStructuredItem.Kind.String => text,
            ScimStructuredItem.Kind.Other => throw ScimRestProblemException.IdempotencyKeyMalformed(
                "The Idempotency-Key field must carry a structured field String, not another item type."),
            ScimStructuredItem.Kind.Invalid => throw ScimRestProblemException.IdempotencyKeyMalformed(
                "The Idempotency-Key field is no valid structured field item."),
            var unknown => throw new InvalidOperationException($"The item kind {unknown} is unknown."),
        };

        return key.Length switch
        {
            0 => throw ScimRestProblemException.IdempotencyKeyUnacceptable(
                "The Idempotency-Key is empty; a key must identify the request it belongs to."),
            > MaximumKeyLength => throw ScimRestProblemException.IdempotencyKeyUnacceptable(
                "The Idempotency-Key is longer than 255 characters."),
            _ => key,
        };
    }

    /// <summary>Answers a retry from the entry that holds its key.</summary>
    private static Task<ScimRestOutcome> ReplayAsync(
        ScimRestRequest request,
        ScimIdempotencyEntry held,
        byte[] fingerprint,
        CancellationToken cancellationToken
    )
    {
        if (!CryptographicOperations.FixedTimeEquals(held.Fingerprint.Span, fingerprint))
        {
            throw ScimRestProblemException.IdempotencyKeyReused();
        }

        if (held.Receipt is not { } receipt)
        {
            throw ScimRestProblemException.IdempotencyKeyOutstanding();
        }

        return receipt.Status >= ScimHttpStatusCodes.BadRequest
            ? Task.FromResult(ScimRestProblem.Replay(receipt.Status, receipt.ProblemCode, request.Channel))
            : ScimRestOperation.ReplayAsync(request, receipt, cancellationToken);
    }

    /// <summary>Stores the receipt of the request, or releases its key when there is none.</summary>
    /// <remarks>
    ///     WHY: The request may be aborted by now. Its key must be settled all the same: a key without a receipt would
    ///     answer every retry of a finished request with 409 until it expires.
    /// </remarks>
    private static async Task SettleAsync(
        Reservation reservation,
        ScimIdempotencyReceipt? receipt
    )
    {
        var (services, store, key, claim, correlationId) = reservation;
        try
        {
            var settled = await (receipt is null
                ? store.ReleaseAsync(key, claim, CancellationToken.None)
                : store.CompleteAsync(key, claim, receipt, CancellationToken.None)).ConfigureAwait(false);

            if (!settled)
            {
                ReservationLost(Logger(services), correlationId);
            }
        }
        catch (Exception error)
        {
            // WHY: The request is finished and its answer is known. A store that fails now must not turn a committed
            // write into a failure, nor hide the failure that ended the request. The store belongs to the host, so its
            // message and its data can carry personal values; only the type of the failure is logged.
            var errorType = error.GetType()
                .ToString();

            if (receipt is null)
            {
                ReleaseFailed(Logger(services), errorType, correlationId);
            }
            else
            {
                ReceiptFailed(Logger(services), errorType, correlationId);
            }
        }
    }

    private static ILogger Logger(
        IServiceProvider services
    ) => services
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger(typeof(ScimRestIdempotency));

    [LoggerMessage(
        4032,
        LogLevel.Warning,
        "The receipt of an answered REST request could not be confirmed as stored: {ErrorType} under correlation "
        + "{CorrelationId}. Its idempotency key may stay held until it expires.")]
    private static partial void ReceiptFailed(
        ILogger logger,
        string errorType,
        Guid correlationId
    );

    [LoggerMessage(
        4033,
        LogLevel.Warning,
        "The idempotency key of a REST request without a receipt could not be released: {ErrorType} under "
        + "correlation {CorrelationId}. It may stay held until it expires.")]
    private static partial void ReleaseFailed(
        ILogger logger,
        string errorType,
        Guid correlationId
    );

    [LoggerMessage(
        4034,
        LogLevel.Warning,
        "A REST request ended after its idempotency key was no longer reserved for it. Its receipt was not stored. "
        + "Correlation: {CorrelationId}.")]
    private static partial void ReservationLost(
        ILogger logger,
        Guid correlationId
    );

    /// <summary>Gets the receipt of a finished request, or null when a retry must run the request again.</summary>
    /// <remarks>
    ///     WHY: A write that took effect keeps its key even when its answer failed, so that a retry learns of the
    ///     write instead of repeating it.
    /// </remarks>
    private static ScimIdempotencyReceipt? Receipt(
        ScimRestRequest request,
        ScimRestOutcome? outcome
    )
    {
        if (request.CommittedWrite() is { } write)
        {
            return new ScimIdempotencyReceipt(write.Status, write.ResourceId, null);
        }

        return outcome is not null && IsFinal(outcome)
            ? new ScimIdempotencyReceipt(outcome.Status, outcome.ResourceId, outcome.ProblemCode)
            : null;
    }

    // WHY: Only an answer that follows from the request alone is final. A conflict, a missing record or member, a
    // refused grant, a rate limit and a server failure can end, and a failed precondition did not perform the method
    // (RFC 9110 section 13.1.1), so their retry runs the request again.
    private static bool IsFinal(
        ScimRestOutcome outcome
    ) => outcome.Status < ScimHttpStatusCodes.BadRequest
        || (outcome.Status is ScimHttpStatusCodes.BadRequest or ScimHttpStatusCodes.UnprocessableContent
            && outcome.ProblemCode != ScimRestProblemCodes.MissingMember);

    /// <summary>Hashes the method, the target and the body of the request.</summary>
    /// <remarks>
    ///     WHY: The hash also covers the key, which the store never sees in clear, so that nobody can confirm a guessed
    ///     record against the stored fingerprint.
    /// </remarks>
    private static async Task<byte[]> FingerprintAsync(
        ScimRestRequest request,
        string key,
        CancellationToken cancellationToken
    )
    {
        var body = ReadOnlyMemory<byte>.Empty;
        if (request.Method != ScimHttpMethods.Delete)
        {
            request.CheckContent();
            body = await request
                .BodyAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return Hash([request.Method, request.Resource.Type.Endpoint, request.Key, key], body.Span);
    }

    /// <summary>Hashes the parts with their lengths, so that no two different part lists share an input.</summary>
    private static byte[] Hash(
        string[] parts,
        ReadOnlySpan<byte> content
    )
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (var part in parts)
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        hash.AppendData(content);

        return hash.GetHashAndReset();
    }

    /// <summary>The key a request reserved, with the claim that names this one reservation.</summary>
    private sealed record Reservation(
        IServiceProvider Services,
        IScimIdempotencyStore Store,
        string Key,
        Guid Claim,
        Guid CorrelationId
    );
}
