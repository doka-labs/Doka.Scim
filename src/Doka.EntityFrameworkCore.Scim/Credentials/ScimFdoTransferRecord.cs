namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Records the temporary voucher copy released to one FDO owner under a source operation.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimFdoTransferRecord
{
    /// <summary>Gets the server-issued operation identifier.</summary>
    public string OperationId { get; internal set; } = "";

    /// <summary>Gets the authorized tenant.</summary>
    public string Tenant { get; internal set; } = "";

    /// <summary>Gets the authorized source inventory.</summary>
    public string Source { get; internal set; } = "";

    /// <summary>Gets the provisioning identity that authorized the operation.</summary>
    public string Actor { get; internal set; } = "";

    /// <summary>Gets the source-owned resource identity.</summary>
    public string ResourceId { get; internal set; } = "";

    /// <summary>Gets the trusted FDO recipient identifier.</summary>
    public string Owner { get; internal set; } = "";

    /// <summary>Gets the field-to-owner mapping identity.</summary>
    public string Mapping { get; internal set; } = "";

    /// <summary>Gets the approved recipient mapping generation.</summary>
    public long Generation { get; internal set; }

    /// <summary>Gets the original absolute UTC deadline.</summary>
    public long ExpiresTicks { get; internal set; }

    /// <summary>Gets the immutable owner-bound envelope until its authorized lifetime ends.</summary>
    [JsonIgnore]
    public byte[]? Envelope { get; internal set; }

    /// <summary>Gets the durable owner acceptance time when the effect is confirmed.</summary>
    public long? ConfirmedTicks { get; internal set; }

    /// <summary>Gets the nonsecret stable target-side proof identifier for durable owner acceptance.</summary>
    public string? EvidenceId { get; internal set; }

    /// <summary>Gets the optimistic concurrency version of this transfer.</summary>
    public long Revision { get; internal set; }

    internal ScimFdoTransferBinding Binding() => new(
        Tenant,
        Source,
        Actor,
        ResourceId,
        OperationId,
        Owner,
        Mapping,
        Generation,
        new DateTimeOffset(ExpiresTicks, TimeSpan.Zero));
}
