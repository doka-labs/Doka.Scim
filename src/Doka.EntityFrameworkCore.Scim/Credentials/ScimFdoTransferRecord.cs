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

    /// <summary>
    ///     Gets the key of the route that accepted the voucher: its tenant, source, owner, mapping and Device
    ///     collection. Only that route delivers, ends and removes the transfer. It is null for a transfer of an
    ///     earlier model whose route the host migration could not prove; no route touches such a transfer.
    /// </summary>
    public string? Pipeline { get; internal set; }

    /// <summary>Gets the approved recipient mapping generation.</summary>
    public long Generation { get; internal set; }

    /// <summary>Gets the UTC time at which the voucher was accepted, the fixed start of its lifetime.</summary>
    public long AcceptedTicks { get; internal set; }

    /// <summary>Gets the delivery policy revision in effect when the voucher was accepted.</summary>
    public string PolicyRevision { get; internal set; } = "";

    /// <summary>Gets the original absolute UTC deadline.</summary>
    public long ExpiresTicks { get; internal set; }

    /// <summary>Gets the immutable owner-bound envelope until its authorized lifetime ends.</summary>
    [JsonIgnore]
    public byte[]? Envelope { get; internal set; }

    /// <summary>
    ///     Gets why the envelope was erased. It is null while the envelope exists and says nothing about the outcome at
    ///     the owner.
    /// </summary>
    /// <remarks>
    ///     The values are <c>confirmed</c>, <c>reconciled</c>, <c>retired</c>, <c>transfer-expired</c>,
    ///     <c>voucher-withdrawn</c> and <c>transfer-unassigned</c>. The host migration sets the last one for a transfer
    ///     without a single proven route. A delivery that stops for <c>maximum-age</c>, <c>budget</c>,
    ///     <c>lease-expired</c> or a failure at the owner records that reason in its delivery message only; the
    ///     envelope then stays until the deadline or the end of the transfer.
    /// </remarks>
    public string? ErasureReason { get; internal set; }

    /// <summary>
    ///     Gets whether the Device gave up this voucher before the transfer ended: it was replaced, removed or deleted
    ///     with the Device.
    /// </summary>
    public bool Withdrawn { get; internal set; }

    /// <summary>
    ///     Gets when the transfer ended, the start of its history retention. It stays null while the delivery message
    ///     is open, also after the envelope has expired.
    /// </summary>
    /// <remarks>
    ///     A transfer ends when the owner confirms it, or when its delivery message was confirmed by a verified effect,
    ///     superseded, cancelled or withdrawn. A message that stopped as blocked or unknown is still open, for example
    ///     after <c>maximum-age</c>, <c>budget</c>, <c>lease-expired</c> or <c>transfer-unassigned</c>.
    /// </remarks>
    public long? EndedTicks { get; internal set; }

    /// <summary>Gets the durable owner acceptance time when the effect is confirmed.</summary>
    public long? ConfirmedTicks { get; internal set; }

    /// <summary>Gets the nonsecret stable target-side proof identifier for durable owner acceptance.</summary>
    public string? EvidenceId { get; internal set; }

    /// <summary>Gets the optimistic concurrency version of this transfer.</summary>
    public long Revision { get; internal set; }

    /// <summary>Erases the voucher copy and records the first reason; an erased copy keeps its reason.</summary>
    internal void Erase(
        string reason
    )
    {
        if (Envelope is not null)
        {
            Envelope = null;
            ErasureReason = reason;
        }
    }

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
