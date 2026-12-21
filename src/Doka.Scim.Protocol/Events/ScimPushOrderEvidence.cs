namespace Doka.Scim.Protocol.Events;

/// <summary>Scoped, independently verified predecessor evidence for a held publisher obligation.</summary>
[PublicAPI]
public sealed class ScimPushOrderEvidence
{
    /// <summary>Identifies the durable authorized host proof.</summary>
    public required Guid EvidenceId { get; init; }

    /// <summary>Confirms reconciliation of a terminal loss before later dependent operations may proceed.</summary>
    public bool ReconciledTerminalGap { get; init; }

    /// <summary>Names only those pending prerequisites the host has independently established for this event.</summary>
    public ScimPushPrerequisites Satisfied { get; init; } = new();
}
