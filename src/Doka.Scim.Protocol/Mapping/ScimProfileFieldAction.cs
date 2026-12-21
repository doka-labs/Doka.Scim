namespace Doka.Scim.Protocol.Mapping;

/// <summary>Action the host applies to its field while guarding current ownership and overrides.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimProfileFieldAction
{
    /// <summary>Write a source-derived value or explicit local override.</summary>
    Assign,

    /// <summary>End provider maintenance while preserving the existing target value.</summary>
    Release,

    /// <summary>Keep the current host value and current management state.</summary>
    Preserve,

    /// <summary>Resume the application's current administrative baseline after release and override removal.</summary>
    RestoreLocal,
}
