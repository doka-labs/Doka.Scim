namespace Doka.Scim.Protocol.Events;

/// <summary>Historical authorized metadata about a blocked, ungenerated Full-only obligation.</summary>
[PublicAPI]
public sealed record ScimPublicationBlock(
    string Transaction,
    string ResourceType,
    string Subject,
    string SubjectUri,
    string Method,
    long Revision,
    DateTimeOffset Occurred,
    string Reason,
    string Agreement,
    IReadOnlyList<string> NoticePaths
);
