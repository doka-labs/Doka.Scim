namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimAsyncOperation.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimAsyncOperation : IScimStorageMetadata
{
    internal ScimAsyncOperation() { }

    internal string TransactionId { get; set; } = string.Empty;
    internal string Tenant { get; set; } = string.Empty;
    internal string Source { get; set; } = string.Empty;
    internal string Actor { get; set; } = string.Empty;
    internal string ResourceType { get; set; } = string.Empty;
    internal string CollectionKey { get; set; } = string.Empty;
    internal string SubjectId { get; set; } = string.Empty;
    internal string Method { get; set; } = string.Empty;
    internal byte[]? Request { get; set; }
    internal string? TraceParent { get; set; }
    internal byte[]? SensitiveBody { get; set; }
    internal long? SensitiveDeadline { get; set; }
    internal byte[]? Result { get; set; }
    internal string? DirectoryUri { get; set; }
    internal string? Directory { get; set; }
    internal int? OriginalIndex { get; set; }
    internal int? ExecutionOrder { get; set; }
    internal long? Started { get; set; }
    internal int? Status { get; set; }
    internal long? ResourceRevision { get; set; }
    internal string? Reason { get; set; }
    internal bool Failed { get; set; }
    internal long Accepted { get; set; }
    internal int Attempts { get; set; }
    internal long NextAttempt { get; set; }
    internal long? Completed { get; set; }
    internal int Revision { get; set; }
}
