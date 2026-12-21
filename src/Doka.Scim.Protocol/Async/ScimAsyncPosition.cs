namespace Doka.Scim.Protocol.Async;

/// <summary>Worker scan continuation ordered by server receipt time and original transaction.</summary>
[PublicAPI]
public sealed record ScimAsyncPosition(
    DateTimeOffset Accepted,
    string TransactionId
);
