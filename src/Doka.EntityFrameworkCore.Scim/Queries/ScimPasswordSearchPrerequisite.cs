namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Identifies a prerequisite for confidential password equality searches.</summary>
[PublicAPI]
public enum ScimPasswordSearchPrerequisite
{
    /// <summary>The host must supply a candidate admission coordinator for authorization and rate limits.</summary>
    CandidateAdmission = ScimPasswordComparisonRequirement.CandidateAdmission,

    /// <summary>The relational store must implement the qualified confidential comparison index.</summary>
    ConfidentialComparisonIndex = ScimPasswordComparisonRequirement.ConfidentialComparisonIndex,
}
