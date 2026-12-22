namespace Doka.Scim.Protocol.Discovery;

/// <summary>The discovery documents and host sections one caller's help page is rendered from.</summary>
/// <param name="Configuration">The caller's service configuration, or null when it may not read it.</param>
/// <param name="ResourceTypes">The caller's resource type list, or null when it may not read it.</param>
/// <param name="Schemas">The caller's schema list, or null when it may not read it.</param>
/// <param name="Channel">The configured channel the caller runs as, or null for a caller without one.</param>
/// <param name="SignInRequired">Whether schemas or resource types are withheld until the caller signs in.</param>
/// <param name="Sections">The host's own sections for the caller.</param>
internal sealed record ScimHelpData(
    JsonObject? Configuration,
    JsonObject? ResourceTypes,
    JsonObject? Schemas,
    ScimChannel? Channel,
    bool SignInRequired,
    IReadOnlyList<ScimHelpSection> Sections
);
