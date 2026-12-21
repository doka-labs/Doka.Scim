namespace Doka.Scim;

/// <summary>Compatibility rules selected by the host for an authenticated provisioning connection.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimCompatibilityProfile
{
    /// <summary>Use the provider's standard SCIM behavior.</summary>
    Default,

    /// <summary>Accept the documented Microsoft Entra provisioning conventions.</summary>
    Entra,

    /// <summary>Use the configured Okta provisioning conventions.</summary>
    Okta,
}
