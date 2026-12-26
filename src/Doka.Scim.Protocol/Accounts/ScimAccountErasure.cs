namespace Doka.Scim.Protocol.Accounts;

/// <summary>Progress of the erasure of retained account data.</summary>
/// <param name="Removed">The rows removed or cleared by this call.</param>
/// <param name="Completed">Whether no erasable row is left.</param>
[PublicAPI]
public sealed record ScimAccountErasure(
    int Removed,
    bool Completed
);
