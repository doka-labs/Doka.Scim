namespace Doka.Scim.Protocol.Async;

/// <summary>The answer to a request that was accepted for asynchronous execution and has not completed.</summary>
/// <param name="Transaction">The transaction identifier of the accepted request.</param>
/// <param name="Location">Where the client finds the result.</param>
/// <param name="RespondAsync">Whether the client asked for an asynchronous answer.</param>
/// <param name="AppliedWait">The wait the provider applied when the client stated one, or null.</param>
/// <param name="Directory">The result directory of an accepted Bulk request, or null.</param>
internal sealed record ScimAsyncAccepted(
    string Transaction,
    string Location,
    bool RespondAsync,
    TimeSpan? AppliedWait,
    string? Directory = null
);
