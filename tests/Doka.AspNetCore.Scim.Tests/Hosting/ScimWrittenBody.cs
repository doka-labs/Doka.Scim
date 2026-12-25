using System.IO;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Counts the body bytes that the endpoints of a test host write.</summary>
/// <remarks>
///     WHY: Kestrel drops a body written for HEAD, and <see cref="HttpClient" /> reads none, so an empty HEAD body at
///     the client holds for every implementation. Only a capture inside the endpoint sees the writes.
/// </remarks>
internal sealed class ScimWrittenBody
{
    private long _bytes;

    /// <summary>Gets the bytes written by all requests so far.</summary>
    internal long Bytes => Interlocked.Read(ref _bytes);

    /// <summary>Puts the capture around an endpoint; use it as <c>EndpointConvention</c> of the test policy.</summary>
    internal void Capture(
        EndpointBuilder endpoint
    )
    {
        if (endpoint.RequestDelegate is not { } inner)
        {
            return;
        }

        endpoint.RequestDelegate = async http =>
        {
            var original = http.Response.Body;
            await using var capture = new MemoryStream();
            http.Response.Body = capture;
            try
            {
                await inner(http);
            }
            finally
            {
                http.Response.Body = original;
            }

            Interlocked.Add(ref _bytes, capture.Length);
            capture.Position = 0;
            await capture.CopyToAsync(original, http.RequestAborted);
        };
    }
}
