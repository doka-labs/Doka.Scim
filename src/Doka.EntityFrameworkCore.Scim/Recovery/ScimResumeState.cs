namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Progress of one administrative decision on one identified target.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimResumeState
{
    /// <summary>The administrator granted a correction and the provider recorded the intent.</summary>
    Accepted,

    /// <summary>Some prerequisites are missing or an earlier effect has an unresolved outcome.</summary>
    Blocked,

    /// <summary>The local projection has been durably scheduled; the target has yet to confirm.</summary>
    AwaitingProjection,

    /// <summary>The authorized effect has been confirmed on this target incarnation.</summary>
    Confirmed,
}
