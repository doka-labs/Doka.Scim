namespace Doka.AspNetCore.Scim.Conditions;

/// <summary>Writes a selected representation as the body and validators of an HTTP response.</summary>
[PublicAPI]
public static class ScimRepresentationWriter
{
    /// <summary>Writes a selected representation of a resource.</summary>
    /// <param name="representation">The selected representation.</param>
    extension(
        ScimSelectedRepresentation representation
    )
    {
        /// <summary>
        ///     Writes the authorized representation. A successful PUT response carries <c>ETag</c> unless the host
        ///     selected <see cref="ScimPutValidatorRule.Rfc9110UntransformedOnly" />, and never carries
        /// <c>Last-Modified</c>, because this method has no proof that the content was stored unchanged.
        /// </summary>
        /// <param name="http">The request whose response receives the representation.</param>
        /// <param name="lastModified">
        ///     The last modification to report, or null. It has no effect on the response to a PUT.
        /// </param>
        public Task WriteAsync(
            HttpContext http,
            DateTimeOffset? lastModified = null
        ) => WriteCoreAsync(representation, http, lastModified, false);

        /// <summary>
        ///     Writes a successful PUT response after comparing the received, committed and selected representation
        ///     data.
        /// </summary>
        /// <remarks>
        ///     The store supplies the committed representation bytes. Only identical data qualifies for
        /// <c>Last-Modified</c> under every rule, and for <c>ETag</c> under
        /// <see cref="ScimPutValidatorRule.Rfc9110UntransformedOnly" />.
        /// </remarks>
        /// <param name="http">The PUT request whose response receives the representation.</param>
        /// <param name="received">The received representation bytes.</param>
        /// <param name="committed">The committed representation bytes the store supplies.</param>
        /// <param name="lastModified">
        ///     The last modification to report for identical data, or null.
        /// </param>
        public Task WritePutAsync(
            HttpContext http,
            ReadOnlyMemory<byte> received,
            ReadOnlyMemory<byte> committed,
            DateTimeOffset? lastModified = null
        )
        {
            ArgumentNullException.ThrowIfNull(representation);
            ArgumentNullException.ThrowIfNull(http);
            if (http.Request.Method != ScimHttpMethods.Put)
            {
                throw new InvalidOperationException("The selected method must be PUT.");
            }

            return WriteCoreAsync(
                representation,
                http,
                lastModified,
                received.Span.SequenceEqual(committed.Span) && committed.Span.SequenceEqual(representation.Body));
        }

        internal Task WriteReadAsync(
            HttpContext http,
            ScimPrivateResponseCache? cache,
            DateTimeOffset? lastModified = null
        ) => WriteCoreAsync(representation, http, lastModified, false, cache);
    }

    private static async Task WriteCoreAsync(
        ScimSelectedRepresentation representation,
        HttpContext http,
        DateTimeOffset? lastModified,
        bool putStoredUntransformed,
        ScimPrivateResponseCache? cache = null
    )
    {
        ArgumentNullException.ThrowIfNull(representation);
        ArgumentNullException.ThrowIfNull(http);
        var response = http.Response;
        var headers = response.Headers;
        headers.AppendCommaSeparatedValues(
            ScimHttpHeaders.Vary,
            ScimHttpHeaders.Accept,
            ScimHttpHeaders.AcceptEncoding);

        if (cache is not null
            && http.Items.ContainsKey(ScimMethodResponse.DefaultCachePolicy)
            && headers.CacheControl == "no-store")
        {
            headers.CacheControl = "private, no-cache, no-transform";
            var vary = headers
                .GetCommaSeparatedValues(ScimHttpHeaders.Vary)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var cacheVary = cache.Vary;

            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < cacheVary.Length; i++)
            {
                var header = cacheVary[i];
                if (vary.Add(header))
                {
                    headers.AppendCommaSeparatedValues(ScimHttpHeaders.Vary, header);
                }
            }
        }
        else
        {
            headers.CacheControl = "no-store, no-transform";
        }

        // WHY: RFC 9110 section 9.3.4 forbids both validators after a PUT unless the content was stored without any
        // transformation. RFC 7644 section 3.14 requires only the entity tag as an HTTP header, so the SCIM rule keeps
        // ETag and never justifies Last-Modified.
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.14
        // https://www.rfc-editor.org/rfc/rfc9110#section-9.3.4
        var describesStoredContent = http.Request.Method != ScimHttpMethods.Put || putStoredUntransformed;
        if (describesStoredContent || ScimPutValidatorOptions.SendsEntityTagAfterTransformation(http))
        {
            headers.ETag = representation.EntityTag;
        }
        else
        {
            headers.Remove(ScimHttpHeaders.ETag);
        }

        // WHY: After a PUT, a time that is already in the headers can describe the representation before the write, and
        // equal bytes do not show otherwise. Only the time the caller passes for this representation is sent.
        if (http.Request.Method == ScimHttpMethods.Put)
        {
            headers.Remove(ScimHttpHeaders.LastModified);
        }

        if (describesStoredContent && lastModified is { } date)
        {
            // WHY: Last-Modified must not be later than the Date of the message; the transport caches its own Date per
            // second, so the answer sends a Date from the same reading of the clock.
            // https://www.rfc-editor.org/rfc/rfc9110#section-8.8.2.1
            var now = (http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();
            var typed = response.GetTypedHeaders();
            typed.Date = now;
            typed.LastModified = date > now
                ? now
                : date;
        }

        if (response.StatusCode == StatusCodes.Status304NotModified)
        {
            return;
        }

        response.ContentType = representation.MediaType;
        response.ContentLength = representation.Body.Length;

        // WHY: ASP.NET Core checks Content-Encoding before committing the response. Pin the
        // selected bytes through middleware, then omit the reserved identity coding on the wire.
        headers.ContentEncoding = representation.Gzip
            ? "gzip"
            : "identity";

        if (!representation.Gzip)
        {
            response.OnStarting(
                static state =>
                {
                    var responseHeaders = (IHeaderDictionary)state;
                    if (responseHeaders.ContentEncoding == "identity")
                    {
                        responseHeaders.Remove(ScimHttpHeaders.ContentEncoding);
                    }

                    return Task.CompletedTask;
                },
                headers);
        }

        if (http.Request.Method != ScimHttpMethods.Head)
        {
            await response
                .Body
                .WriteAsync(representation.Body.AsMemory(), http.RequestAborted)
                .ConfigureAwait(false);
        }
    }
}
