namespace Doka.Scim.Protocol.Search;

internal static class ScimPasswordComparisonReadiness
{
    internal static ImmutableArray<ScimPasswordComparisonRequirement> Missing(
        bool hasCandidateAdmission
    ) => hasCandidateAdmission
        ? [ScimPasswordComparisonRequirement.ConfidentialComparisonIndex]
        :
        [
            ScimPasswordComparisonRequirement.CandidateAdmission,
            ScimPasswordComparisonRequirement.ConfidentialComparisonIndex,
        ];
}
