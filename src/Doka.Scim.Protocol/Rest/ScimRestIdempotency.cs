namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     Enforces the Idempotency-Key of a REST POST (draft-ietf-httpapi-idempotency-key-header-09): a missing key is
///     400, a key reused for a different request is 422, a retry while the first request runs is 409, and a retry
///     after it answered receives the same answer.
/// </summary>
internal static class ScimRestIdempotency
{
    private const int MaximumKeyLength = 255;

    // WHY: A stored answer starts with the status, the problem flag, the modification time in Unix milliseconds
    // (or the smallest long for none) and the length of the entity tag.
    private const int Header = sizeof(int) + 1 + sizeof(long) + sizeof(int);
    private const int ModifiedAt = sizeof(int) + 1;
    private const string Purpose = "Doka.Scim.Rest.Idempotency.v1";

    /// <summary>Runs a POST at most once per idempotency key and replays its answer to retries.</summary>
    internal static async Task<ScimRestOutcome> RunAsync(
        ScimRestRequest request,
        Func<ScimRestRequest, ReadOnlyMemory<byte>, Action, CancellationToken, Task<ScimRestOutcome>> create,
        CancellationToken cancellationToken
    )
    {
        var key = Parse(request.IdempotencyKey);
        var context = request.Context(ScimHttpMethods.Post);
        var services = context.Services;

        // WHY: The key belongs to the caller's tenant, source and client, and a caller that lost the grant receives
        // no stored answer.
        var access = await ScimResourceOperation
            .AuthorizeAsync(
                services,
                context.Caller,
                context.ChannelId,
                ScimChannelKind.Rest,
                request.Resource.Type,
                ScimHttpMethods.Post,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        var store = services.GetService<IScimIdempotencyStore>();
        var protector = services
            .GetService<IDataProtectionProvider>()
            ?.CreateProtector(Purpose);

        if (store is null
            || protector is null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "Idempotent requests are unavailable.");
        }

        request.CheckContent();
        var body = await request
            .ReadBodyAsync(cancellationToken)
            .ConfigureAwait(false);

        var scope = access.Scope;
        var storageKey = Convert.ToHexStringLower(
            Hash([scope.TenantId, scope.SourceId, scope.ActorId, request.Channel.Prefix, key], default));

        var fingerprint = Hash([request.Resource.Type.Endpoint, request.Key], body.Span);
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var held = await store
            .ReserveAsync(
                storageKey,
                fingerprint,
                clock.GetUtcNow() + request.Channel.IdempotencyRetention,
                cancellationToken)
            .ConfigureAwait(false);

        if (held is not null)
        {
            return Replay(held, fingerprint, protector);
        }

        var committed = false;
        ScimRestOutcome outcome;
        try
        {
            outcome = await create(request, body, () => committed = true, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (!request.ResponseStarted())
        {
            outcome = ScimRestProblem.From(error);
        }
        catch
        {
            await (committed
                ? store.CompleteAsync(storageKey, protector.Protect(Serialize(Created())), CancellationToken.None)
                : store.ReleaseAsync(storageKey, CancellationToken.None)).ConfigureAwait(false);

            throw;
        }

        if (committed || IsFinal(outcome.Status))
        {
            // WHY: A committed creation keeps its key even when rendering its answer failed, so that a retry learns
            // of the creation instead of running it again into a conflict with its own record.
            var stored = committed && outcome.Status != ScimHttpStatusCodes.Created
                ? Created()
                : outcome;

            await store
                .CompleteAsync(storageKey, protector.Protect(Serialize(stored)), cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await store
                .ReleaseAsync(storageKey, cancellationToken)
                .ConfigureAwait(false);
        }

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
            throw ScimRestIdempotencyProblem.Missing();
        }

        var key = ScimStructuredItem.Parse(values, out var text) switch
        {
            ScimStructuredItem.Kind.String => text,
            ScimStructuredItem.Kind.Other => throw ScimRestIdempotencyProblem.Malformed(
                "The Idempotency-Key field must carry a structured field String, not another item type."),
            _ => throw ScimRestIdempotencyProblem.Malformed(
                "The Idempotency-Key field is no valid structured field item."),
        };

        return key.Length switch
        {
            0 => throw ScimRestIdempotencyProblem.Unacceptable(
                "The Idempotency-Key is empty; a key must identify the request it belongs to."),
            > MaximumKeyLength => throw ScimRestIdempotencyProblem.Unacceptable(
                "The Idempotency-Key is longer than 255 characters."),
            _ => key,
        };
    }

    private static ScimRestOutcome Replay(
        ScimIdempotencyEntry held,
        byte[] fingerprint,
        IDataProtector protector
    )
    {
        if (!CryptographicOperations.FixedTimeEquals(held.Fingerprint.Span, fingerprint))
        {
            throw ScimRestIdempotencyProblem.Reused();
        }

        if (held.Answer is not { } answer)
        {
            throw ScimRestIdempotencyProblem.Outstanding();
        }

        byte[] stored;
        try
        {
            stored = protector.Unprotect(answer.ToArray());
        }
        catch (CryptographicException)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The stored answer is unavailable.");
        }

        var tagLength = BinaryPrimitives.ReadInt32BigEndian(stored.AsSpan(Header - sizeof(int)));
        var bodyStart = Header + tagLength;
        var modified = BinaryPrimitives.ReadInt64BigEndian(stored.AsSpan(ModifiedAt));

        return new ScimRestOutcome
        {
            Status = BinaryPrimitives.ReadInt32BigEndian(stored),
            IsProblem = stored[sizeof(int)] != 0,
            LastModified = modified == long.MinValue
                ? null
                : DateTimeOffset.FromUnixTimeMilliseconds(modified),
            EntityTag = tagLength == 0
                ? null
                : Encoding.UTF8.GetString(stored, Header, tagLength),
            Body = stored.Length > bodyStart
                ? stored[bodyStart..]
                : null,
        };
    }

    // WHY: A retry of a timeout, a conflict, a rate limit or a server failure may succeed, so these answers release
    // the key instead of becoming the answer every retry receives. A failed precondition did not perform the
    // method, so there is no result to replay (RFC 9110 section 13.1.1).
    private static bool IsFinal(
        int status
    ) => status < ScimHttpStatusCodes.InternalServerError
        && status is not (ScimHttpStatusCodes.RequestTimeout
            or ScimHttpStatusCodes.Conflict
            or ScimHttpStatusCodes.PreconditionFailed
            or ScimHttpStatusCodes.TooManyRequests);

    /// <summary>The answer to a committed creation whose record could not be rendered.</summary>
    private static ScimRestOutcome Created() => new() { Status = ScimHttpStatusCodes.Created };

    /// <summary>
    ///     Writes the status, the problem flag, the modification time, the entity tag and the body of an answer.
    /// </summary>
    private static byte[] Serialize(
        ScimRestOutcome outcome
    )
    {
        var body = outcome.Body ?? [];
        var tag = Encoding.UTF8.GetBytes(outcome.EntityTag ?? string.Empty);
        var stored = new byte[Header + tag.Length + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(stored, outcome.Status);
        stored[sizeof(int)] = outcome.IsProblem
            ? (byte)1
            : (byte)0;

        BinaryPrimitives.WriteInt64BigEndian(
            stored.AsSpan(ModifiedAt),
            outcome.LastModified?.ToUnixTimeMilliseconds() ?? long.MinValue);

        BinaryPrimitives.WriteInt32BigEndian(stored.AsSpan(Header - sizeof(int)), tag.Length);
        tag.CopyTo(stored, Header);
        body.CopyTo(stored, Header + tag.Length);

        return stored;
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
}
