namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Distinguishes restored management from an explicitly authorized new provisioning operation.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimResumeAction
{
    /// <summary>Resume management of the same identified target.</summary>
    ResumeManagement,

    /// <summary>Use an expressly authorized host correction on the same target.</summary>
    HostCompensation,

    /// <summary>Create a new explicitly identified target through its active provisioning adapter.</summary>
    ProvisionReplacement,
}
