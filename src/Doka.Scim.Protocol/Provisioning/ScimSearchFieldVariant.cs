namespace Doka.Scim.Protocol.Provisioning;

/// <summary>A disjoint and frozen restriction of the parent authorization for the listed resources.</summary>
[PublicAPI]
public sealed record ScimSearchFieldVariant(
    IReadOnlySet<string> Ids,
    Func<string, bool> CanReadSchema,
    Func<string, string, bool> CanReadField,
    string VersionVariant
);
