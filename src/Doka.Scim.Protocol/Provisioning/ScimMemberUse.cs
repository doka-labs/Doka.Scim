namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Identifies the member agreement a queued request was accepted under.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimMemberUse(
    string Client,
    string ResourceType,
    string Version,
    string Fingerprint
);
