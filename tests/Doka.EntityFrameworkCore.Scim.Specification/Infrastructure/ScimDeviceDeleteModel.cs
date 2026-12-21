namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The tables a host keeps for device network contributions and the receipts of their withdrawal.</summary>
internal static class ScimDeviceDeleteModel
{
    /// <summary>Maps the contribution and receipt tables.</summary>
    internal static void ConfigureModel(
        ModelBuilder model
    )
    {
        model
            .Entity<ScimDeviceBinding>()
            .ToTable("HostDeviceDeleteContributions")
            .HasKey(row => row.Key);

        model
            .Entity<ScimDeviceBinding>()
            .Property(row => row.Device)
            .HasMaxLength(64);

        model
            .Entity<ScimDeviceBinding>()
            .Property(row => row.Owner)
            .HasMaxLength(24);

        model
            .Entity<ScimDeviceReceipt>()
            .ToTable("HostDeviceDeleteReceipts")
            .HasKey(row => row.Id);

        model
            .Entity<ScimDeviceReceipt>()
            .Property(row => row.Operation)
            .HasMaxLength(64);

        model
            .Entity<ScimDeviceReceipt>()
            .HasIndex(row => row.Operation)
            .IsUnique();
    }
}

/// <summary>A network contribution of a device, owned by one source.</summary>
internal sealed class ScimDeviceBinding
{
    public Guid Key { get; init; }

    public string Owner { get; init; } = "";

    public string Device { get; init; } = "";

    public long Generation { get; init; }
}

/// <summary>The receipt of a staged or confirmed withdrawal of a contribution.</summary>
internal sealed class ScimDeviceReceipt
{
    public Guid Id { get; init; }

    public string Operation { get; init; } = "";

    public string? ResourceType { get; init; }

    public string? ResourceEndpoint { get; init; }

    public string? SchemaId { get; init; }

    public string? Device { get; init; }
}
