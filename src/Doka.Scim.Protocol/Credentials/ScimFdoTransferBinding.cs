namespace Doka.Scim.Protocol.Credentials;

/// <summary>Source, recipient, policy version and immutable deadline of a single accepted transfer.</summary>
[PublicAPI]
public sealed record ScimFdoTransferBinding(
    string Tenant,
    string Source,
    string Actor,
    string ResourceId,
    string OperationId,
    string Owner,
    string Mapping,
    long Generation,
    DateTimeOffset Expires
);
