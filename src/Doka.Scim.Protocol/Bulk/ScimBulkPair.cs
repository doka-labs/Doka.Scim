namespace Doka.Scim.Protocol.Bulk;

/// <summary>Independent dispatches in their original order.</summary>
[PublicAPI]
public sealed record ScimBulkPair(
    ScimBulkCompletion First,
    ScimBulkCompletion Second
);
