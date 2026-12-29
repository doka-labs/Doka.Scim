namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimResourceRecord
{
    /// <summary>Exact encoded inventory identifier.</summary>
    public string InventoryKey { get; internal set; } = string.Empty;

    /// <summary>Index key for tenant and provisioning source.</summary>
    public string InventoryDigest { get; internal set; } = string.Empty;

    /// <summary>Exact scalar search key of the public resource identifier.</summary>
    public string IdMatch { get; internal set; } = string.Empty;

    /// <summary>Full Unicode sort key for the public resource identifier.</summary>
    public string IdSort { get; internal set; } = string.Empty;

    /// <summary>Leading order bytes of the public ID.</summary>
    public long IdBucket { get; internal set; }

    // WHY: MariaDB and MySQL cannot index the whole sort key and do not sort by an index on its start. Only their
    // models map this member, as a column with an index of its own.
    /// <summary>Leading part of the sort key of the public ID.</summary>
    internal string IdOrderPrefix { get; set; } = string.Empty;

    /// <summary>Exact search key of the source identifier.</summary>
    public string? ExternalMatch { get; internal set; }

    /// <summary>Index key of the source identifier within the inventory, null without a source identifier.</summary>
    public string? ExternalKey { get; internal set; }

    /// <summary>Unicode sort key of the source identifier.</summary>
    public string? ExternalSort { get; internal set; }

    /// <summary>Leading order bytes of the source identifier.</summary>
    public long ExternalBucket { get; internal set; }

    /// <summary>Canonical caseless search key of the display name.</summary>
    public string? DisplayMatch { get; internal set; }

    /// <summary>Index key of the caseless display name within the inventory, null without a display name.</summary>
    public string? DisplayKey { get; internal set; }

    /// <summary>Unicode sort key for the normalized display name.</summary>
    public string? DisplaySort { get; internal set; }

    /// <summary>Leading order bytes of the display name.</summary>
    public long DisplayBucket { get; internal set; }
}
