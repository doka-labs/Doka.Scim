namespace Doka.Scim.Protocol.Events;

/// <summary>Original compact SETs releasable to this receiver and the presence of further releasable items.</summary>
[PublicAPI]
public sealed record ScimSetPollPage(
    IReadOnlyDictionary<string, string> Sets,
    bool MoreAvailable
);
