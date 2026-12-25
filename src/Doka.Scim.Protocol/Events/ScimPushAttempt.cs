namespace Doka.Scim.Protocol.Events;

/// <summary>Active lease for the exact feed item and physical HTTP attempt.</summary>
[PublicAPI]
public sealed record ScimPushAttempt(
    ScimSetItem Item,
    string Lease,
    int Number,
    DateTimeOffset Started,
    DateTimeOffset Deadline
)
{
    /// <summary>Receiver response or transport failure timestamp observed by the particular local attempt.</summary>
    public DateTimeOffset? ObservedAt { get; init; }

    /// <summary>Reports a malformed Retry-After value without retaining untrusted header text.</summary>
    public bool InvalidRetryAfter { get; init; }

    /// <summary>Why this attempt ended without an answer. Null when the receiver answered.</summary>
    public ScimPushFailure? Failure { get; init; }

    /// <summary>The W3C trace context of the operation that published the item, if one was active.</summary>
    public string? TraceParent { get; init; }
}
