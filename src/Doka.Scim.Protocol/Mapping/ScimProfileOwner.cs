namespace Doka.Scim.Protocol.Mapping;

/// <summary>Field-specific owner sources and an optional deterministic aggregation rule.</summary>
[PublicAPI]
public sealed record ScimProfileOwner(
    string Destination,
    IReadOnlyList<string> Sources,
    Func<IReadOnlyList<ScimProfileContribution>, ScimProfileChoice>? Resolve = null,
    bool ClearOnRelease = false
);
