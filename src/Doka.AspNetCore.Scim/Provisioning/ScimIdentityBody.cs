namespace Doka.AspNetCore.Scim.Provisioning;

internal static class ScimIdentityBody
{
    internal const string SupportedMediaTypes = "application/scim+json, application/json";

    internal static async Task<ReadOnlyMemory<byte>> ReadAsync(
        HttpRequest request,
        int limit,
        CancellationToken cancellationToken
    )
    {
        if (request.ContentType is { } contentType
            && (!MediaTypeHeaderValue.TryParse(contentType, out var type)
                || !(type.MediaType.Equals("application/scim+json", StringComparison.OrdinalIgnoreCase)
                    || type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase))))
        {
            request.HttpContext.Response.Headers.Accept = SupportedMediaTypes;
            if (HttpMethods.IsPatch(request.Method))
            {
                request.HttpContext.Response.Headers[ScimHttpHeaders.AcceptPatch] = SupportedMediaTypes;
            }

            throw new ScimProtocolException(
                ScimHttpStatusCodes.UnsupportedMediaType,
                null,
                "The request media type is unsupported.");
        }

        var bytes = await ReadContentAsync(request, limit, cancellationToken)
            .ConfigureAwait(false);

        return ScimJsonInput.WithoutPreamble(bytes);
    }

    internal static async Task<ReadOnlyMemory<byte>> ReadContentAsync(
        HttpRequest request,
        int limit,
        CancellationToken cancellationToken
    )
    {
        if (request.ContentLength > limit)
        {
            throw ScimContentDecoding.TooLarge(limit);
        }

        // WHY: Reception has its own time limit and does not consume the operation budget of the request.
        using var receiving = ScimOperationBudget.Suspend(ScimHttpOperationContext.For(request.HttpContext));
        var codings = ScimContentCodings.ReadCodings(request);
        var services = request.HttpContext.RequestServices;
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var maximum = ScimRequestBodyOptions.ForRequest(request.HttpContext)
            .MaximumReceptionTime;

        if (maximum <= TimeSpan.Zero
            || maximum.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw new InvalidOperationException(
                "The configured SCIM body reception time is outside the supported timer range.");
        }

        using var buffer = new MemoryStream();
        using var rented = MemoryPool<byte>.Shared.Rent(16384);
        var chunk = rented.Memory;
        var wireComplete = request.ContentLength == 0;
        var start = clock.GetTimestamp();
        using var deadline = new CancellationTokenSource(maximum, clock);
        var deadlineCancellationToken = deadline.Token;
        using var linked =
            CancellationTokenSource.CreateLinkedTokenSource(deadlineCancellationToken, cancellationToken);

        try
        {
            while (true)
            {
                CheckDeadline();
                var read = await request
                    .Body
                    .ReadAsync(chunk, linked.Token)
                    .ConfigureAwait(false);

                CheckDeadline();
                wireComplete = read == 0 || request.ContentLength == buffer.Length + read;
                if (read == 0)
                {
                    break;
                }

                ScimContentDecoding.Append(buffer, chunk.Span[..read], limit);
            }

            ReadOnlyMemory<byte> bytes = buffer
                .GetBuffer()
                .AsMemory(0, checked((int)buffer.Length));

            for (var i = codings.Length - 1; i >= 0; i--)
            {
                bytes = ScimContentDecoding.Decode(bytes, codings[i], limit, CheckDeadline);
            }

            CheckDeadline();

            return bytes;
        }
        catch (OperationCanceledException) when (deadlineCancellationToken.IsCancellationRequested
            && !cancellationToken.IsCancellationRequested)
        {
            throw Expired();
        }
        finally
        {
            // WHY: The body can carry a password, and the pool hands the memory to other code.
            CryptographicOperations.ZeroMemory(chunk.Span);
        }

        void CheckDeadline()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (clock.GetElapsedTime(start) >= maximum
                || deadlineCancellationToken.IsCancellationRequested)
            {
                throw Expired();
            }
        }

        ScimProtocolException Expired() => wireComplete
            ? new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The received request could not be decoded within the configured time.")
            : new ScimProtocolException(
                ScimHttpStatusCodes.RequestTimeout,
                null,
                "The request body was not received within the configured time.");
    }
}
