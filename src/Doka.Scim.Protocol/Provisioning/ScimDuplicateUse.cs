namespace Doka.Scim.Protocol.Provisioning;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimDuplicateUse(
    string Client,
    string Method,
    string Endpoint,
    string Version,
    string Fingerprint
);
