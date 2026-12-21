namespace Doka.Scim.Protocol.Events;

/// <summary>
///     The transport-free input of one RFC 8935 push receipt or RFC 8936 poll: the addressed feed, the request
///     metadata and the supplier that the operation calls at the point where it needs the body.
/// </summary>
/// <remarks>
///     WHY: The body is read through a supplier because reading it can fail, and that failure must keep its place
///     after the authorization, the method and the media type checks.
/// </remarks>
internal sealed class ScimSetDeliveryRequest
{
    /// <summary>Gets whether the request pushes a SET; otherwise it polls.</summary>
    internal required bool Push { get; init; }

    /// <summary>Gets the addressed feed.</summary>
    internal required string FeedId { get; init; }

    /// <summary>Gets the method exactly as the caller sent it.</summary>
    internal required string Method { get; init; }

    /// <summary>Gets the raw content type, or null when the request names none.</summary>
    internal required string? ContentType { get; init; }

    /// <summary>Gets the raw content language field lines.</summary>
    internal required string?[] ContentLanguage { get; init; }

    /// <summary>Reads the request body; called once, after the method and media type checks.</summary>
    internal required Func<CancellationToken, Task<ReadOnlyMemory<byte>>> ReadBodyAsync { get; init; }
}
