namespace Doka.Scim.Protocol.Async;

/// <summary>
///     The transport-free result of one retrieval of an asynchronous result, for the channel to answer with.
/// </summary>
internal sealed record ScimAsyncResultOutcome
{
    /// <summary>Gets the shape of the answer.</summary>
    internal required ScimAsyncResultAnswer Answer { get; init; }

    /// <summary>Gets the allowed methods, for a method answer.</summary>
    internal string? Allow { get; init; }

    /// <summary>Gets the transaction identifier of the pending operation, for a pending answer.</summary>
    internal string? Transaction { get; init; }

    /// <summary>Gets the response status, for a selected answer.</summary>
    internal int Status { get; init; }

    /// <summary>Gets the selected representation, for a selected answer.</summary>
    internal ScimSelectedRepresentation? Representation { get; init; }

    /// <summary>Gets the completion time a selected completion reports as its last modification.</summary>
    internal DateTimeOffset? Modified { get; init; }
}
