namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimSetDelivery.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimSetDelivery : IScimStorageMetadata
{
    internal ScimSetDelivery() { }

    internal string Key { get; set; } = string.Empty;
    internal string Feed { get; set; } = string.Empty;
    internal string Id { get; set; } = string.Empty;
    internal string Digest { get; set; } = string.Empty;
    internal byte[]? Content { get; set; }
    internal long Created { get; set; }
    internal int TransportSize { get; set; }
    internal long? Processed { get; set; }
    internal string? ProcessingRevision { get; set; }
    internal long? Releasable { get; set; }
    internal string? ReleaseEvidence { get; set; }
    internal bool HistoryRemoved { get; set; }
    internal bool Attempted { get; set; }
    internal long? Acknowledged { get; set; }
    internal long? Ended { get; set; }
    internal long? LateAcknowledged { get; set; }
    internal string? TerminationRevision { get; set; }
    internal string? TerminationEvidence { get; set; }
    internal string? RecoveryPolicy { get; set; }
    internal bool ReceiverError { get; set; }
    internal string? Transaction { get; set; }
    internal string? ResourceType { get; set; }
    internal string? SubjectUri { get; set; }
    internal string? Subject { get; set; }
    internal string? Method { get; set; }
    internal long? Revision { get; set; }
    internal string? Reason { get; set; }
    internal string? Agreement { get; set; }
    internal string? Lease { get; set; }
    internal string? Installation { get; set; }
    internal string? Receiver { get; set; }
    internal int Attempt { get; set; }
    internal long? FirstAttempt { get; set; }
    internal long? Started { get; set; }
    internal long? Deadline { get; set; }
    internal long? FailureTime { get; set; }
    internal long? NextAttempt { get; set; }
    internal bool? InvalidRetryAfter { get; set; }
    internal string DisclosureKey { get; set; } = string.Empty;
    internal long? DispatchOrder { get; set; }
    internal long Stage { get; set; }
    internal string? TraceParent { get; set; }
    internal string? DependencyKey { get; set; }
    internal string? CreationProof { get; set; }
    internal long? RetryAfter { get; set; }
    internal long? Window { get; set; }
    internal long? Delay { get; set; }
    internal string? AttemptPolicy { get; set; }
    internal int? Outcome { get; set; }
    internal int? Failure { get; set; }
    internal string? Paths { get; set; }
}
