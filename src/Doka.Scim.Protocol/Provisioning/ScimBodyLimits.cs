namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The decoding limits the host sets for the incoming body of one operation.</summary>
internal readonly record struct ScimBodyLimits(
    int MaximumJsonDepth,
    int MaximumPatchOperations,
    ScimFilterLimits PatchPathLimits
);
