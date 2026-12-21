namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The changed fields of one resource whose revision a write advanced.</summary>
internal sealed record ScimChannelChange(
    ScimResourceTypeDefinition Type,
    ScimResourceRecord Resource,
    IReadOnlyCollection<ScimChannelField> Changed
);
