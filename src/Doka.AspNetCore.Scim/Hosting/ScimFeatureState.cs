namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Describes the effective configuration of a capability within the inspected host binding.</summary>
[PublicAPI]
public enum ScimFeatureState
{
    /// <summary>The capability is enabled and its inspected prerequisites are available.</summary>
    Active,

    /// <summary>The host explicitly disabled this capability for the binding.</summary>
    ExplicitlyDisabled,

    /// <summary>A required service or configuration prerequisite is missing.</summary>
    MissingPrerequisite,

    /// <summary>The capability requires a distinct integration approval that is still outstanding.</summary>
    ApprovalRequired,
}
