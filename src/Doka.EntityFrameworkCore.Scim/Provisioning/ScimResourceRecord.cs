namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Shared identity, profile and revision metadata for a provisioned resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[PrimaryKey(nameof(StorageKey))]
public sealed partial class ScimResourceRecord
{
    /// <summary>Scoped internal identity link.</summary>
    public required string StorageKey { get; init; }

    /// <summary>Base schema bound when this resource was created.</summary>
    public string BaseSchemaId { get; init; } = string.Empty;

    /// <summary>Stable tenant identity.</summary>
    public required string TenantId { get; init; }

    /// <summary>Stable provisioning source identity.</summary>
    public required string SourceId { get; init; }

    /// <summary>Opaque public SCIM resource identifier.</summary>
    public required string Id { get; init; }

    /// <summary>Registered resource type.</summary>
    public required string ResourceType { get; init; }

    /// <summary>Optional source-issued identifier.</summary>
    public string? ExternalId { get; init; }

    /// <summary>The <c>displayName</c> as submitted, or null when the resource has none.</summary>
    public string? DisplayName { get; init; }

    /// <summary>UTC ticks at creation.</summary>
    public required long CreatedUtcTicks { get; init; }

    /// <summary>UTC ticks at last resource modification.</summary>
    public required long ModifiedUtcTicks { get; init; }

    /// <summary>Committed resource revision.</summary>
    public required long Revision { get; init; }
}
