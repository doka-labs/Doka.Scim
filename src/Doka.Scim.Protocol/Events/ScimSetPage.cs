namespace Doka.Scim.Protocol.Events;

/// <summary>Persisted SETs chosen for this poll and the existence of further pending deliveries.</summary>
[PublicAPI]
public sealed record ScimSetPage(
    IReadOnlyList<ScimSetItem> Items,
    bool MoreAvailable
);
