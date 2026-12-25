namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Connects the write of a file record with the journal entries it causes.</summary>
internal sealed class ScimFileWrite
{
    internal ScimFileWrite(
        string runId,
        long? position
    )
    {
        RunId = runId;
        Position = position;
    }

    /// <summary>Gets the id of the run.</summary>
    internal string RunId { get; }

    /// <summary>Gets the position of the record in the file, or null for a resource the file no longer lists.</summary>
    internal long? Position { get; }

    /// <summary>
    ///     Gets or sets the id of the operation that wrote the journal entry, or null while nothing was written.
    /// </summary>
    internal string? OperationId { get; set; }
}
