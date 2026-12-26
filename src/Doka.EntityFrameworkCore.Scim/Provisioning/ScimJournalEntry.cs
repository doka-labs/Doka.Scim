namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Committed evidence of a change to an individual resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimJournalEntry
{
    /// <summary>Digest used for exact source-scoped retention lookup.</summary>
    public string InventoryDigest { get; init; } = string.Empty;

    /// <summary>Schema identifier applicable to this committed revision.</summary>
    public string SchemaId { get; init; } = string.Empty;

    /// <summary>Version of the historical values format.</summary>
    public int FormatVersion { get; init; } = 1;

    /// <summary>Explicitly released ordinary changed values encoded by canonical leaf path.</summary>
    [JsonIgnore]
    internal string? ReleasedValues { get; init; }

    /// <summary>Release-independent correlation metadata for staged mappings and destination work.</summary>
    [JsonIgnore]
    internal string? MappingLinks { get; set; }

    /// <summary>Authenticated evidence binding the accepted conditional request to this revision.</summary>
    [JsonIgnore]
    internal string? WriteConfirmation { get; init; }

    /// <summary>Scoped internal resource identity.</summary>
    public required string StorageKey { get; init; }

    /// <summary>Stable tenant identity.</summary>
    public required string TenantId { get; init; }

    /// <summary>Stable source identity.</summary>
    public required string SourceId { get; init; }

    /// <summary>Public identifier of the changed resource.</summary>
    public required string ResourceId { get; init; }

    /// <summary>Type of the changed resource.</summary>
    public required string ResourceType { get; init; }

    /// <summary>Host-authorized actor.</summary>
    public required string ActorId { get; init; }

    /// <summary>What changed the resource, such as <c>membership</c> for a change of its group members.</summary>
    public required string Operation { get; init; }

    /// <summary>Server-issued operation correlation identifier.</summary>
    public required string OperationId { get; init; }

    /// <summary>Id of the file run that caused the change, or null.</summary>
    public string? RunId { get; init; }

    /// <summary>Position of the record in the file of the run, or null.</summary>
    public long? RunPosition { get; init; }

    /// <summary>Revision preceding the change.</summary>
    public long? PreviousRevision { get; init; }

    /// <summary>Resulting resource revision.</summary>
    public required long Revision { get; init; }

    /// <summary>Server UTC time of the change in ticks.</summary>
    public required long ChangedUtcTicks { get; init; }

    /// <summary>Space-delimited canonical attribute paths changed by the operation.</summary>
    public required string ChangedAttributes { get; init; }
}
