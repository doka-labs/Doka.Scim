namespace Doka.Scim.Protocol.Events;

/// <summary>An activation or deactivation confirmed by the owning application or transactional mapping.</summary>
[PublicAPI]
public sealed record ScimConfirmedLifecycle(
    bool Active,
    string EffectRevision
);
