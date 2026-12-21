namespace Doka.Scim.Protocol.Events;

/// <summary>The transport-free result of one push receipt or poll, for the channel to answer with.</summary>
internal sealed record ScimSetDeliveryOutcome
{
    /// <summary>Gets the shape of the answer.</summary>
    internal required ScimSetDeliveryAnswer Answer { get; init; }

    /// <summary>Gets the methods to allow, for a method answer.</summary>
    internal string? Allow { get; init; }

    /// <summary>Gets the expected content type, for an unsupported media type answer.</summary>
    internal string? Accept { get; init; }

    /// <summary>Gets the RFC 8936 poll result, for a poll answer.</summary>
    internal JsonObject? Result { get; init; }
}
